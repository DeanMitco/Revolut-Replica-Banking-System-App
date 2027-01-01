using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using RevolutReplica.Identity.Api.Infrastructure;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Endpoints.Kyc;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.IntegrationTests;

public class OpenIddictAuthorizationRequestTests : IAsyncLifetime
{
    private const string RedirectUri = "http://127.0.0.1:49152/callback";
    private const string ClientDisplayName = "Banking & Test";
    private const string TestPassword = "TestPassword123!";
    private const string CodeVerifier = "test-verifier-0123456789012345678901234567890123456789";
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
        IdentityTestDatabase.VerifyTarget(db.Database.GetDbConnection());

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
        descriptor.Permissions.Add(Permissions.Prefixes.Scope + KycController.ReadScope);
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
    [InlineData(false, "allow", HttpStatusCode.BadRequest)]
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

    private async Task<string> SignInForAuthorizationAsync(string email, Dictionary<string, string?>? parameters = null)
    {
        parameters ??= RequestParameters(clientId, RedirectUri);
        AddS256(parameters);
        var requestPath = await CacheRequestAsync(parameters);

        await LoginAsync(email, requestPath);
        return requestPath;
    }

    private async Task LoginAsync(string email, string requestPath)
    {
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
    }

    [Fact]
    public async Task ConsentAllowsCodeExchangeOnceAndPreservesSubject()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var path = await SignInForAuthorizationAsync(email);
        var code = await AllowAsync(path);

        using var response = await ExchangeAsync(code);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bearer", tokens.GetProperty("token_type").GetString());
        Assert.NotEmpty(tokens.GetProperty("access_token").GetString()!);
        Assert.True(tokens.GetProperty("expires_in").GetInt64() > 0);
        var idToken = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(tokens.GetProperty("id_token").GetString());
        Assert.Equal(user.Id, idToken.Subject);
        Assert.Equal("https://localhost:7001/", idToken.Issuer);
        Assert.Contains(clientId, idToken.Audiences);
        Assert.DoesNotContain(idToken.Claims, claim => claim.Type == "identity_security_stamp");

        using var replay = await ExchangeAsync(code);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal("invalid_grant", (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("code_verifier", "wrong-verifier-0123456789012345678901234567890123456789")]
    [InlineData("code_verifier", "")]
    [InlineData("redirect_uri", "http://127.0.0.1:49152/wrong")]
    [InlineData("client_id", "unregistered-client")]
    public async Task CodeExchangeRejectsInvalidProofOrBinding(string parameter, string value)
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        var code = await AllowAsync(await SignInForAuthorizationAsync(email));

        using var response = await ExchangeAsync(code, parameter, value);

        Assert.Equal(parameter == "client_id" ? HttpStatusCode.Unauthorized : HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(error.TryGetProperty("error", out _));
        Assert.False(error.TryGetProperty("access_token", out _));
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("locked")]
    [InlineData("stamp")]
    public async Task CodeExchangeRechecksAccountAfterCodeWasIssued(string change)
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var code = await AllowAsync(await SignInForAuthorizationAsync(email));
        var result = change switch
        {
            "deleted" => await test.Users.DeleteAsync(user),
            "locked" => await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10)),
            _ => await test.Users.UpdateSecurityStampAsync(user)
        };
        Assert.True(result.Succeeded);

        using var response = await ExchangeAsync(code);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task ConsentRechecksLockoutAfterFormWasDisplayed()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var path = await SignInForAuthorizationAsync(email);
        var fields = await ConsentFieldsAsync(path);
        Assert.True((await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10))).Succeeded);
        fields["decision"] = "allow";
        using var body = new FormUrlEncodedContent(fields);

        using var response = await client.PostAsync("/connect/authorize", body);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("prompt", "login")]
    [InlineData("max_age", "0")]
    public async Task ReauthenticationRequestRequiresLoginAgainThenAllowsConsent(string parameter, string value)
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        await SignInForAuthorizationAsync(email);
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters[parameter] = value;
        AddS256(parameters);
        var path = await CacheRequestAsync(parameters);
        await LoginAsync(email, path);

        var code = await AllowAsync(path);
        using var response = await ExchangeAsync(code);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        var idToken = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(tokens.GetProperty("id_token").GetString());
        Assert.Contains(idToken.Claims, claim => claim.Type == "auth_time");
    }

    [Fact]
    public async Task MaxAgeRejectsOldSessionWithoutPromptingWhenPromptIsNone()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<RevolutReplica.Identity.Api.Domain.ApplicationUser>>();
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var cookie = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow.AddMinutes(-10),
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10)
        }, IdentityConstants.ApplicationScheme);
        client.DefaultRequestHeaders.Add("Cookie", $"{cookie.Cookie.Name}={cookie.TicketDataFormat.Protect(ticket)}");
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters["max_age"] = "60";
        parameters["prompt"] = "none";
        AddS256(parameters);

        using var response = await client.GetAsync(await CacheRequestAsync(parameters));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal("login_required", QueryHelpers.ParseQuery(location.Query)["error"].ToString());
    }

    [Fact]
    public async Task BrowserDemoCompletesLoginConsentAndRealTokenExchange()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        WebApplicationFactory<Program>? demoFactory = null;
        try
        {
            demoFactory = factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["ConsentBrowserDemo"] = "true" }));
                builder.ConfigureServices(services => services.AddHttpClient("ConsentBrowserDemo")
                    .ConfigurePrimaryHttpMessageHandler(() => demoFactory!.Server.CreateHandler()));
            });
            using var browser = demoFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost:7001"), AllowAutoRedirect = false
            });
            using var start = await browser.GetAsync("/dev/consent");
            Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
            using var cache = await browser.GetAsync(start.Headers.Location);
            using var challenge = await browser.GetAsync(cache.Headers.Location);
            using var loginPage = await browser.GetAsync(challenge.Headers.Location);
            Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
            var token = Regex.Match(await loginPage.Content.ReadAsStringAsync(),
                "<input\\b[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
            Assert.True(token.Success);
            using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email, ["Password"] = TestPassword,
                ["ReturnUrl"] = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["ReturnUrl"].ToString(),
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value)
            });
            using var login = await browser.PostAsync("/account/login", credentials);
            using var consent = await browser.GetAsync(login.Headers.Location);
            Assert.Equal(HttpStatusCode.OK, consent.StatusCode);
            var fields = Regex.Matches(await consent.Content.ReadAsStringAsync(),
                "<input\\b[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]+)\"[^>]*>")
                .ToDictionary(match => match.Groups[1].Value, match => WebUtility.HtmlDecode(match.Groups[2].Value));
            fields["decision"] = "allow";
            using var decision = new FormUrlEncodedContent(fields);
            using var allowed = await browser.PostAsync("/connect/authorize", decision);
            using var result = await browser.GetAsync(allowed.Headers.Location);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            Assert.Contains("Anmeldung erfolgreich.", await result.Content.ReadAsStringAsync());
            Assert.Contains("KYC-Status ist Pending", await result.Content.ReadAsStringAsync());
            using var repeatedCallback = await browser.GetAsync(allowed.Headers.Location);
            Assert.Equal(HttpStatusCode.BadRequest, repeatedCallback.StatusCode);
        }
        finally
        {
            if (demoFactory is not null)
            {
                using var cleanupScope = demoFactory.Services.CreateScope();
                var manager = cleanupScope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
                var demo = await manager.FindByClientIdAsync("local-consent-browser");
                if (demo is not null)
                {
                    await manager.DeleteAsync(demo);
                }
                await demoFactory.DisposeAsync();
            }
        }
    }

    private async Task<Dictionary<string, string>> ConsentFieldsAsync(string path)
    {
        using var page = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("name=\"decision\" value=\"allow\"", html);
        return Regex.Matches(html, "<input\\b[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]+)\"[^>]*>")
            .ToDictionary(match => match.Groups[1].Value, match => WebUtility.HtmlDecode(match.Groups[2].Value));
    }

    [Fact]
    public async Task GatewayCanIntrospectKycTokenAndRotateItsSecretOnRestart()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters["scope"] = "openid kyc.read";
        using var exchange = await ExchangeAsync(await AllowAsync(await SignInForAuthorizationAsync(email, parameters)));
        exchange.EnsureSuccessStatusCode();
        var tokens = await exchange.Content.ReadFromJsonAsync<JsonElement>();
        var token = tokens.GetProperty("access_token").GetString()!;
        var firstSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var nextSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        WebApplicationFactory<Program> StartWithSecret(string secret) => factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["OpenIddict:GatewayClientSecret"] = secret })));

        var options = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost:7001") };
        try
        {
            await using (var firstHost = StartWithSecret(firstSecret))
            using (var firstClient = firstHost.CreateClient(options))
            {
                var discovery = await firstClient.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");
                Assert.Equal("https://localhost:7001/connect/introspect", discovery.GetProperty("introspection_endpoint").GetString());
                using var result = await IntrospectAsync(firstClient, firstSecret, token);
                result.EnsureSuccessStatusCode();
                var claims = await result.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(claims.GetProperty("active").GetBoolean());
                Assert.Equal(user.Id, claims.GetProperty("sub").GetString());
                Assert.Contains("kyc.read", claims.GetProperty("scope").GetString()!.Split(' '));
            }

            await using var nextHost = StartWithSecret(nextSecret);
            using var nextClient = nextHost.CreateClient(options);
            using var denied = await IntrospectAsync(nextClient, firstSecret, token);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            using var valid = await IntrospectAsync(nextClient, nextSecret, token);
            valid.EnsureSuccessStatusCode();
            Assert.True((await valid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("active").GetBoolean());
            using var unknown = await IntrospectAsync(nextClient, nextSecret, "unknown-token");
            unknown.EnsureSuccessStatusCode();
            Assert.False((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("active").GetBoolean());
        }
        finally
        {
            var gateway = await applications.FindByClientIdAsync(KycController.Audience);
            if (gateway is not null)
            {
                await applications.DeleteAsync(gateway);
            }
        }
    }

    private static async Task<HttpResponseMessage> IntrospectAsync(HttpClient client, string secret, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/introspect");
        var credentials = KycController.Audience + ":" + WebUtility.UrlEncode(secret);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(credentials)));
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token });
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task KycReturnsOnlyTokenOwnersCurrentStatus()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, TestPassword);
        var otherUser = await test.CreateUserAsync(test.NewEmail(), TestPassword);
        otherUser.KycStatus = KycStatus.Rejected;
        Assert.True((await test.Users.UpdateAsync(otherUser)).Succeeded);
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters["scope"] = "openid kyc.read";
        var path = await SignInForAuthorizationAsync(email, parameters);
        using var consent = await client.GetAsync(path);
        Assert.Contains("Die App möchte deinen aktuellen KYC-Status lesen.", WebUtility.HtmlDecode(await consent.Content.ReadAsStringAsync()));
        using var exchange = await ExchangeAsync(await AllowAsync(path));
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var tokens = await exchange.Content.ReadFromJsonAsync<JsonElement>();
        var token = tokens.GetProperty("access_token").GetString()!;
        using var first = await GetKycAsync(token, "?userId=" + otherUser.Id);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Pending", (await first.Content.ReadFromJsonAsync<KycStatusResponse>())!.Status);
        Assert.True(first.Headers.CacheControl?.NoStore);

        user.KycStatus = KycStatus.Approved;
        Assert.True((await test.Users.UpdateAsync(user)).Succeeded);
        using var updated = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Approved", (await updated.Content.ReadFromJsonAsync<KycStatusResponse>())!.Status);
        Assert.True((await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10))).Succeeded);
        using var locked = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        Assert.True((await test.Users.DeleteAsync(user)).Succeeded);
        using var deleted = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, deleted.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task KycRequiresValidBearerToken(string? token)
    {
        using var response = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task KycRejectsBrowserCookieIdTokenAndMissingScope()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        var code = await AllowAsync(await SignInForAuthorizationAsync(email));
        using var cookieOnly = await client.GetAsync("/api/v1/kyc/me");
        Assert.Equal(HttpStatusCode.Unauthorized, cookieOnly.StatusCode);
        using var exchange = await ExchangeAsync(code);
        var tokens = await exchange.Content.ReadFromJsonAsync<JsonElement>();
        using var idToken = await GetKycAsync(tokens.GetProperty("id_token").GetString()!);
        Assert.Equal(HttpStatusCode.Unauthorized, idToken.StatusCode);
        using var noScope = await GetKycAsync(tokens.GetProperty("access_token").GetString()!);
        Assert.Equal(HttpStatusCode.Forbidden, noScope.StatusCode);
    }

    [Fact]
    public async Task KycRejectsAccessTokenAfterAuthorizationCodeReplay()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, TestPassword);
        var parameters = RequestParameters(clientId, RedirectUri);
        parameters["scope"] = "openid kyc.read";
        var code = await AllowAsync(await SignInForAuthorizationAsync(email, parameters));
        using var exchange = await ExchangeAsync(code);
        var tokens = await exchange.Content.ReadFromJsonAsync<JsonElement>();
        var token = tokens.GetProperty("access_token").GetString()!;
        using var valid = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var replay = await ExchangeAsync(code);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var revoked = await GetKycAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    private async Task<HttpResponseMessage> GetKycAsync(string? token, string query = "")
    {
        using var api = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost:7001"), AllowAutoRedirect = false
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kyc/me" + query);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return await api.SendAsync(request);
    }

    private async Task<string> AllowAsync(string path)
    {
        var fields = await ConsentFieldsAsync(path);
        fields["decision"] = "allow";
        using var body = new FormUrlEncodedContent(fields);
        using var response = await client.PostAsync("/connect/authorize", body);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(RedirectUri, location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("test-state", query["state"].ToString());
        Assert.False(query.ContainsKey("error"));
        Assert.False(string.IsNullOrEmpty(query["code"]));
        return query["code"].ToString();
    }

    private async Task<HttpResponseMessage> ExchangeAsync(string code, string? parameter = null, string? value = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri, ["code_verifier"] = CodeVerifier
        };
        if (parameter is not null)
        {
            parameters[parameter] = value!;
        }
        using var body = new FormUrlEncodedContent(parameters);
        return await client.PostAsync("/connect/token", body);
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
        parameters["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(CodeVerifier)));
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
