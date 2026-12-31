using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using System.Net.Http.Headers;
using RevolutReplica.Identity.Api.Endpoints.Kyc;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.Api.Development;

internal static class ConsentBrowserDemo
{
    private const string ClientId = "local-consent-browser";
    private const string CallbackPath = "/dev/consent/result";
    private const string CallbackUri = "https://localhost:7001" + CallbackPath;
    private const string StateCookie = "__Secure-ConsentDemoState";
    private sealed record LoginAttempt(string State, string Verifier, DateTimeOffset ExpiresAt);

    public static async Task MapAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var clients = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await clients.FindByClientIdAsync(ClientId);
        if (application is null)
        {
            await clients.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = ClientId,
                DisplayName = "Lokale Browser-Testapp",
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Explicit,
                RedirectUris = { new Uri(CallbackUri) },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.GrantTypes.AuthorizationCode,
                    Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + KycController.ReadScope }
            });
        }
        else if (!await clients.HasPermissionAsync(application, Permissions.Endpoints.Token) ||
                 !await clients.HasPermissionAsync(application, Permissions.Prefixes.Scope + KycController.ReadScope))
        {
            var descriptor = new OpenIddictApplicationDescriptor();
            await clients.PopulateAsync(descriptor, application);
            descriptor.Permissions.Add(Permissions.Endpoints.Token);
            descriptor.Permissions.Add(Permissions.Prefixes.Scope + KycController.ReadScope);
            await clients.UpdateAsync(application, descriptor);
        }

        var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("ConsentBrowserDemo.LoginAttempt.v1");
        app.MapGet("/dev/consent", (HttpContext context) =>
        {
            var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            context.Response.Headers.CacheControl = "no-store";
            var attempt = new LoginAttempt(state, verifier, DateTimeOffset.UtcNow.AddMinutes(10));
            context.Response.Cookies.Append(StateCookie, protector.Protect(JsonSerializer.Serialize(attempt)), new CookieOptions
            {
                Path = CallbackPath, HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10)
            });
            return Results.Redirect(QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
            {
                ["client_id"] = ClientId, ["redirect_uri"] = CallbackUri, ["response_type"] = "code",
                ["scope"] = Scopes.OpenId + " " + KycController.ReadScope, ["state"] = state, ["code_challenge_method"] = CodeChallengeMethods.Sha256,
                ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            }));
        });

        app.MapGet(CallbackPath, async (HttpContext context, IHttpClientFactory httpClients) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            LoginAttempt? attempt = null;
            if (context.Request.Cookies.TryGetValue(StateCookie, out var cookie))
            {
                try
                {
                    attempt = JsonSerializer.Deserialize<LoginAttempt>(protector.Unprotect(cookie));
                }
                catch (CryptographicException) { }
                catch (JsonException) { }
            }
            context.Response.Cookies.Delete(StateCookie, new CookieOptions { Path = CallbackPath, Secure = true });
            if (attempt is null || attempt.ExpiresAt < DateTimeOffset.UtcNow || context.Request.Query["state"] != attempt.State)
            {
                return Results.BadRequest("Starte den Browsertest erneut unter /dev/consent.");
            }
            if (context.Request.Query["error"] == Errors.AccessDenied)
            {
                return Results.Text("Du hast den Zugriff für die lokale Testapp abgelehnt.");
            }
            if (context.Request.Query.ContainsKey("error") || string.IsNullOrEmpty(context.Request.Query["code"]))
            {
                return Results.BadRequest("Die Anmeldung wurde nicht abgeschlossen.");
            }
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = GrantTypes.AuthorizationCode, ["code"] = context.Request.Query["code"].ToString(),
                ["client_id"] = ClientId, ["redirect_uri"] = CallbackUri, ["code_verifier"] = attempt.Verifier
            });
            using var httpClient = httpClients.CreateClient("ConsentBrowserDemo");
            using var response = await httpClient.PostAsync("/connect/token", body, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                return Results.BadRequest("Der Code konnte nicht eingelöst werden. Starte die Anmeldung erneut.");
            }
            var tokens = await response.Content.ReadFromJsonAsync<JsonElement>(context.RequestAborted);
            if (!tokens.TryGetProperty("access_token", out var accessToken) || string.IsNullOrEmpty(accessToken.GetString()))
            {
                return Results.BadRequest("Die Token-Antwort war unvollständig.");
            }
            using var kycRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kyc/me");
            kycRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.GetString());
            using var kycResponse = await httpClient.SendAsync(kycRequest, context.RequestAborted);
            if (!kycResponse.IsSuccessStatusCode)
            {
                return Results.BadRequest("Der geschützte KYC-Status konnte nicht abgerufen werden.");
            }
            var kyc = await kycResponse.Content.ReadFromJsonAsync<KycStatusResponse>(context.RequestAborted);
            return Results.Text($"Anmeldung erfolgreich. Dein KYC-Status ist {kyc?.Status}.");
        });
    }
}
