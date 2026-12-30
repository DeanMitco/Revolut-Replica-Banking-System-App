using System.Security.Cryptography;
using System.Text;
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

    public static async Task MapAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var clients = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        if (await clients.FindByClientIdAsync(ClientId) is null)
        {
            await clients.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = ClientId,
                DisplayName = "Lokale Browser-Testapp",
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Explicit,
                RedirectUris = { new Uri(CallbackUri) },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.GrantTypes.AuthorizationCode, Permissions.ResponseTypes.Code }
            });
        }

        app.MapGet("/dev/consent", (HttpContext context) =>
        {
            var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Cookies.Append(StateCookie, state, new CookieOptions
            {
                Path = CallbackPath, HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10)
            });
            return Results.Redirect(QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
            {
                ["client_id"] = ClientId, ["redirect_uri"] = CallbackUri, ["response_type"] = "code",
                ["scope"] = Scopes.OpenId, ["state"] = state, ["code_challenge_method"] = CodeChallengeMethods.Sha256,
                ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            }));
        });

        app.MapGet(CallbackPath, (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var state = context.Request.Cookies[StateCookie];
            if (string.IsNullOrEmpty(state) || context.Request.Query["state"] != state)
            {
                return Results.BadRequest("Starte den Browsertest erneut unter /dev/consent.");
            }

            context.Response.Cookies.Delete(StateCookie, new CookieOptions { Path = CallbackPath, Secure = true });
            return context.Request.Query["error"] == Errors.AccessDenied
                ? Results.Text("Du hast den Zugriff für die lokale Testapp abgelehnt.")
                : Results.BadRequest("Für diesen Browsertest wird eine Ablehnung erwartet.");
        });
    }
}
