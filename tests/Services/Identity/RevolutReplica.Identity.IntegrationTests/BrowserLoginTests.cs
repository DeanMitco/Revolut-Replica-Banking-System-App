using System.Net;
using System.Text.RegularExpressions;
using RevolutReplica.Identity.Api.Domain;

namespace RevolutReplica.Identity.IntegrationTests;

public class BrowserLoginTests
{
    private const string LoginPath = "/account/login";
    private const string ValidPassword = "TestPassword123!";

    [Fact]
    public async Task LoginFormRejectsHttp()
    {
        await using var test = new IdentityTestSession();

        using var response = await test.Client.GetAsync(LoginPath);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNoIdentityCookie(response);
    }

    [Fact]
    public async Task LoginFormIncludesAntiforgeryToken()
    {
        await using var test = new IdentityTestSession();
        using var browser = test.CreateBrowserClient();

        using var response = await browser.GetAsync(LoginPath);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(FindAntiforgeryToken(html));
        Assert.Contains("name=\"Email\"", html);
        Assert.Contains("name=\"Password\"", html);
    }

    [Fact]
    public async Task LoginRequiresAntiforgeryToken()
    {
        await using var test = new IdentityTestSession();
        using var browser = test.CreateBrowserClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "test@example.com",
            ["Password"] = ValidPassword
        });

        using var response = await browser.PostAsync(LoginPath, form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNoIdentityCookie(response);
    }

    [Fact]
    public async Task ValidLoginCreatesSecureCookieAndReturnsToLocalUrl()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, ValidPassword);
        Assert.Equal(KycStatus.Pending, user.KycStatus);
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser, "/health/public");

        using var response = await PostLogin(browser, token, email, ValidPassword, "/health/public");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/health/public", response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var identityCookie = Assert.Single(cookies, value => value.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        Assert.Contains("secure", identityCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", identityCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", identityCookie, StringComparison.OrdinalIgnoreCase);

        using var index = await browser.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Contains("Du bist angemeldet", await index.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task InvalidPasswordDoesNotCreateIdentityCookie()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, email, "WrongPassword123!");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid login attempt.", html);
        Assert.DoesNotContain("WrongPassword123!", html);
        AssertNoIdentityCookie(response);
    }

    [Fact]
    public async Task MissingEmailShowsValidationWithoutReturningPassword()
    {
        await using var test = new IdentityTestSession();
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, string.Empty, ValidPassword);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("The Email field is required.", html);
        Assert.DoesNotContain(ValidPassword, html);
        AssertNoIdentityCookie(response);
    }

    [Fact]
    public async Task UnknownUserGetsTheSameGenericLoginError()
    {
        await using var test = new IdentityTestSession();
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, test.NewEmail(), ValidPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid login attempt.", await response.Content.ReadAsStringAsync());
        AssertNoIdentityCookie(response);
    }

    [Fact]
    public async Task LockedOutUserCannotSignInWithCorrectPassword()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, ValidPassword);
        var lockout = await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));
        Assert.True(lockout.Succeeded);
        Assert.True(await test.Users.IsLockedOutAsync(user));
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, email, ValidPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invalid login attempt.", await response.Content.ReadAsStringAsync());
        AssertNoIdentityCookie(response);
    }

    [Theory]
    [InlineData("https://example.com/outside")]
    [InlineData("//example.com/outside")]
    public async Task LoginRejectsExternalReturnUrlBeforeSigningIn(string returnUrl)
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, email, ValidPassword, returnUrl);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNoIdentityCookie(response);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("https://example.com/outside")]
    [InlineData("//example.com/outside")]
    public async Task LoginFormRejectsExternalReturnUrl(string returnUrl)
    {
        await using var test = new IdentityTestSession();
        using var browser = test.CreateBrowserClient();

        using var response = await browser.GetAsync($"{LoginPath}?returnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task LoginWithoutReturnUrlRedirectsToLandingPage()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);
        using var browser = test.CreateBrowserClient();
        var token = await GetAntiforgeryToken(browser);

        using var response = await PostLogin(browser, token, email, ValidPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    private static async Task<string> GetAntiforgeryToken(HttpClient browser, string? returnUrl = null)
    {
        var path = returnUrl is null ? LoginPath : $"{LoginPath}?returnUrl={Uri.EscapeDataString(returnUrl)}";
        using var response = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return FindAntiforgeryToken(await response.Content.ReadAsStringAsync());
    }

    private static string FindAntiforgeryToken(string html)
    {
        var input = Regex.Match(html, "<input\\b[^>]*name=\"__RequestVerificationToken\"[^>]*>", RegexOptions.IgnoreCase);
        Assert.True(input.Success, "The login form must include an antiforgery token.");
        var value = Regex.Match(input.Value, "value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(value.Success, "The antiforgery token must have a value.");
        return WebUtility.HtmlDecode(value.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostLogin(
        HttpClient browser, string token, string email, string password, string? returnUrl = null)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Email"] = email,
            ["Password"] = password,
            ["ReturnUrl"] = returnUrl ?? string.Empty
        });
        return await browser.PostAsync(LoginPath, form);
    }

    private static void AssertNoIdentityCookie(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            Assert.DoesNotContain(cookies, value => value.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        }
    }
}
