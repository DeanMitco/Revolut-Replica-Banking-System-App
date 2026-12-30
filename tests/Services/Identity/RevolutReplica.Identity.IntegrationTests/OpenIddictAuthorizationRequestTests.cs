using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using RevolutReplica.Identity.Api.Infrastructure;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.IntegrationTests;

public class OpenIddictAuthorizationRequestTests : IAsyncLifetime
{
    private const string RedirectUri = "http://127.0.0.1:49152/callback";
    private const string ClientDisplayName = "Banking & Test";
    private const string TestPassword = "TestPassword123!";
    private IdentityApiFactory factory = null!;
    private IServiceScope scope = null!;
    private IOpenIddictApplicationManager applications = null!;
    private object? registeredApplication;
    private HttpClient client = null!;
    private string clientId = null!;

    public async Task InitializeAsync()
    {
        factory = new IdentityApiFactory();
        scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityAppDbContext>();
        var connection = db.Database.GetDbConnection();
        Assert.Equal("(localdb)\\MSSQLLocalDB", connection.DataSource);
        Assert.Equal("RevolutReplica.Identity.Tests", connection.Database);

        applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        clientId = $"integration-test-{Guid.NewGuid():N}";
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Explicit,
            DisplayName = ClientDisplayName
        };
        descriptor.RedirectUris.Add(new Uri(RedirectUri));
        descriptor.Permissions.Add(Permissions.Endpoints.Authorization);
        descriptor.Permissions.Add(Permissions.Endpoints.Token);
        descriptor.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
        descriptor.Permissions.Add(Permissions.ResponseTypes.Code);
        registeredApplication = await applications.CreateAsync(descriptor);

        client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost:7001"),
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task ValidAuthorizationRequestRedirectsToLoginAndPreservesRequest()
    {
        var parameters = RequestParameters(clientId, RedirectUri);
        AddS256(parameters);
        var requestPath = await CacheRequestAsync(parameters);

        using var response = await client.GetAsync(requestPath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal("/account/login", location.AbsolutePath);
        var loginQuery = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(requestPath, loginQuery["ReturnUrl"].ToString());
    }

    [Fact]
    public async Task PromptNoneWithoutSessionReturnsLoginRequiredToRegisteredClient()
    {
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters["prompt"] = "none";
        AddS256(parameters);

        using var response = await client.GetAsync(await CacheRequestAsync(parameters));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(RedirectUri, location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("login_required", query["error"].ToString());
        Assert.Equal("test-state", query["state"].ToString());
        Assert.False(query.ContainsKey("code"));
    }

    [Fact]
    public async Task AuthorizationAfterLoginDisplaysRegisteredClientAndOpenIdPermission()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        var returnUrl = await SignInForAuthorizationAsync(email);

        using var response = await client.GetAsync(returnUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Null(response.Headers.Location);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains($"<h1>Bei {WebUtility.HtmlEncode(ClientDisplayName)} anmelden</h1>", html);
        Assert.Contains("Die App möchte dich anhand deiner Benutzer-ID erkennen.", WebUtility.HtmlDecode(html));
    }

    [Fact]
    public async Task AuthorizationRejectsSessionWhenAccountWasDeletedAfterLogin()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var returnUrl = await SignInForAuthorizationAsync(email);
        Assert.True((await test.Users.DeleteAsync(user)).Succeeded);

        using var response = await client.GetAsync(returnUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task PromptNoneAfterLoginReturnsConsentRequiredToRegisteredClient()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        await SignInForAuthorizationAsync(email);
        var parameters = RequestParameters(clientId, RedirectUri);
        AddS256(parameters);
        parameters["prompt"] = "none";
        using var response = await client.GetAsync(await CacheRequestAsync(parameters));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(RedirectUri, location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("consent_required", query["error"].ToString());
        Assert.Equal("test-state", query["state"].ToString());
        Assert.False(query.ContainsKey("code"));
    }

    [Theory]
    [InlineData(true, "deny", HttpStatusCode.Redirect)]
    [InlineData(false, "deny", HttpStatusCode.BadRequest)]
    [InlineData(true, "other", HttpStatusCode.BadRequest)]
    public async Task ConsentFormRequiresTokenAndExplicitDenial(bool includeToken, string decision, HttpStatusCode status)
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        var returnUrl = await SignInForAuthorizationAsync(email);
        using var page = await client.GetAsync(returnUrl);
        var html = await page.Content.ReadAsStringAsync();
        var form = Regex.Match(html, @"<form\b[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(form.Success);
        Assert.Contains("action=\"/connect/authorize\"", form.Value);
        Assert.Contains("name=\"decision\" value=\"deny\"", form.Value);
        var fields = Regex.Matches(form.Value, "<input\\b[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]+)\"[^>]*>")
            .ToDictionary(match => match.Groups[1].Value, match => WebUtility.HtmlDecode(match.Groups[2].Value));
        Assert.Equal(clientId, fields["client_id"]);
        Assert.Equal(QueryHelpers.ParseQuery(new Uri(client.BaseAddress!, returnUrl).Query)["request_uri"].ToString(), fields["request_uri"]);
        if (!includeToken)
        {
            Assert.True(fields.Remove("__RequestVerificationToken"));
        }
        fields["decision"] = decision;
        using var body = new FormUrlEncodedContent(fields);

        using var response = await client.PostAsync("/connect/authorize", body);

        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.Redirect)
        {
            var location = Assert.IsType<Uri>(response.Headers.Location);
            Assert.Equal(RedirectUri, location.GetLeftPart(UriPartial.Path));
            var query = QueryHelpers.ParseQuery(location.Query);
            Assert.Equal("access_denied", query["error"].ToString());
            Assert.Equal("test-state", query["state"].ToString());
            Assert.False(query.ContainsKey("code"));
        }
    }

    private async Task<string> CacheRequestAsync(Dictionary<string, string?> parameters)
    {
        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = new Uri(client.BaseAddress!, Assert.IsType<Uri>(response.Headers.Location));
        Assert.Equal("/connect/authorize", location.AbsolutePath);
        Assert.False(string.IsNullOrEmpty(QueryHelpers.ParseQuery(location.Query)["request_uri"]));
        return location.PathAndQuery;
    }

    private async Task<string> SignInForAuthorizationAsync(string email)
    {
        var parameters = RequestParameters(clientId, RedirectUri);
        AddS256(parameters);
        var requestPath = await CacheRequestAsync(parameters);

        using var authorization = await client.GetAsync(requestPath);
        var loginLocation = Assert.IsType<Uri>(authorization.Headers.Location);
        using var loginPage = await client.GetAsync(loginLocation);
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        var html = await loginPage.Content.ReadAsStringAsync();
        var input = Regex.Match(html, "<input\\b[^>]*name=\"__RequestVerificationToken\"[^>]*>", RegexOptions.IgnoreCase);
        Assert.True(input.Success);
        var token = Regex.Match(input.Value, "value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(token.Success);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value),
            ["Email"] = email,
            ["Password"] = TestPassword,
            ["ReturnUrl"] = requestPath
        });

        using var login = await client.PostAsync("/account/login", form);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal(requestPath, login.Headers.Location?.OriginalString);
        return requestPath;
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("plain")]
    public async Task AuthorizationRejectsMissingOrPlainPkce(string scenario)
    {
        var parameters = RequestParameters(clientId, RedirectUri);
        if (scenario == "plain")
        {
            parameters["code_challenge"] = new string('A', 43);
            parameters["code_challenge_method"] = "plain";
        }

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        await AssertAuthorizationError(response, "code_challenge");
    }

    [Fact]
    public async Task AuthorizationRejectsUnknownClientWithoutRedirecting()
    {
        var parameters = RequestParameters($"unknown-{Guid.NewGuid():N}", RedirectUri);
        AddS256(parameters);

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await AssertAuthorizationError(response, "client_id");
    }

    [Fact]
    public async Task AuthorizationRejectsUnregisteredRedirectWithoutRedirecting()
    {
        var parameters = RequestParameters(clientId, "https://example.com/unregistered");
        AddS256(parameters);

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await AssertAuthorizationError(response, "redirect_uri");
    }

    private static Dictionary<string, string?> RequestParameters(string client, string redirectUri) => new()
    {
        ["client_id"] = client,
        ["response_type"] = "code",
        ["redirect_uri"] = redirectUri,
        ["scope"] = "openid",
        ["state"] = "test-state"
    };

    private static void AddS256(Dictionary<string, string?> parameters)
    {
        parameters["code_challenge"] = new string('A', 43);
        parameters["code_challenge_method"] = "S256";
    }

    private static async Task AssertAuthorizationError(HttpResponseMessage response, string expectedParameter)
    {
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.NotNull(response.Headers.Location);
            Assert.Equal(RedirectUri, response.Headers.Location.GetLeftPart(UriPartial.Path));
            var query = QueryHelpers.ParseQuery(response.Headers.Location.Query);
            Assert.True(query.ContainsKey("error"));
            Assert.False(query.ContainsKey("code"));
            Assert.Contains(expectedParameter, query["error_description"].ToString(), StringComparison.OrdinalIgnoreCase);
            return;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedParameter, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"code\":", body, StringComparison.OrdinalIgnoreCase);
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (registeredApplication is not null)
            {
                await applications.DeleteAsync(registeredApplication);
            }
        }
        finally
        {
            client?.Dispose();
            scope?.Dispose();
            if (factory is not null)
            {
                await factory.DisposeAsync();
            }
        }
    }
}
