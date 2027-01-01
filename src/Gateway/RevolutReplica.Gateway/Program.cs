using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using RevolutReplica.Gateway;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["SecretsDirectory"] is { Length: > 0 } secretsDirectory)
{
    builder.Configuration.AddKeyPerFile(secretsDirectory);
}

builder.Services.AddHealthChecks();
builder.Services.AddAuthentication();
builder.Services.AddOpenIddict().AddValidation(options =>
{
    const string audience = "identity-api";
    options.AddAudiences(audience);
    options.UseIntrospection().SetClientId(audience);
    options.UseSystemNetHttp();
    options.UseAspNetCore().DisableAccessTokenExtractionFromQueryString().DisableAccessTokenExtractionFromBodyForm();
});
builder.Services.AddOptions<OpenIddictValidationOptions>().Configure<IConfiguration>((options, configuration) =>
{
    if (!Uri.TryCreate(configuration["OpenIddict:Issuer"], UriKind.Absolute, out var issuer) ||
        issuer.Scheme != Uri.UriSchemeHttps)
    {
        throw new InvalidOperationException("Set OpenIddict:Issuer to the HTTPS address of Identity.");
    }

    var secret = configuration["OpenIddict:GatewayClientSecret"];
    if (string.IsNullOrWhiteSpace(secret))
    {
        throw new InvalidOperationException("Set OpenIddict:GatewayClientSecret to the gateway's introspection credential.");
    }

    options.Issuer = issuer;
    options.ClientSecret = secret;
}).ValidateOnStart();
builder.Services.AddAuthorizationBuilder().AddPolicy("KycRead", policy => policy
    .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
    .RequireAuthenticatedUser()
    .RequireAssertion(context => context.User.HasScope("kyc.read")));
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddConfigFilter<IdentityClusterHttpsFilter>();

var app = builder.Build();

app.UseRouting();
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps && context.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    await next(context);
});
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/public");
app.MapReverseProxy();

app.Run();

public partial class Program { }
