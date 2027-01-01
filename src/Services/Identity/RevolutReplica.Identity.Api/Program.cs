using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using RevolutReplica.Identity.Api.Infrastructure;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Development;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using RevolutReplica.Identity.Api.Endpoints.Kyc;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

if (args.Contains("--healthcheck"))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    try
    {
        using var response = await client.GetAsync("http://localhost:8080/health/ready");
        Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException) { Environment.ExitCode = 1; }
    catch (TaskCanceledException) { Environment.ExitCode = 1; }
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["SecretsDirectory"] is { Length: > 0 } secretsDirectory)
{
    builder.Configuration.AddKeyPerFile(secretsDirectory);
}

if (builder.Configuration.GetValue<bool>("migrate"))
{
    var options = new DbContextOptionsBuilder<IdentityAppDbContext>()
        .UseSqlServer(builder.Configuration.GetConnectionString("identity_vault"))
        .UseOpenIddict().Options;
    await using var database = new IdentityAppDbContext(options);
    await database.Database.MigrateAsync();
    return;
}

builder.Services.AddHealthChecks().AddCheck<IdentityDatabaseHealthCheck>("identity-database", tags: ["ready"]);
builder.Services.AddDbContext<IdentityAppDbContext>(options =>
{
    options.UseSqlServer(builder.Configuration.GetConnectionString("identity_vault"));

    options.UseOpenIddict();
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<IdentityAppDbContext>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/account/login";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.SlidingExpiration = false;
});
builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();
if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
{
    var certificate = X509CertificateLoader.LoadPkcs12FromFile(
        builder.Configuration["OpenIddict:EncryptionCertificatePath"]!,
        builder.Configuration["OpenIddict:CertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
    builder.Services.AddDataProtection().SetApplicationName("RevolutReplica.Identity")
        .PersistKeysToFileSystem(new DirectoryInfo(keyPath)).ProtectKeysWithCertificate(certificate);
}
builder.Services.AddHttpClient("ConsentBrowserDemo", client =>
{
    client.BaseAddress = new Uri("https://localhost:7001");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddOpenIddict()
    .AddCore(options =>
    {
        options.UseEntityFrameworkCore()
               .UseDbContext<IdentityAppDbContext>();
    })
    .AddServer(options => {
        options.SetAuthorizationEndpointUris("/connect/authorize").AllowAuthorizationCodeFlow();
        options.SetTokenEndpointUris("/connect/token");
        options.RequireProofKeyForCodeExchange();
        options.Configure(server => server.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain));
        options.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
        options.EnableAuthorizationRequestCaching();
        options.RegisterScopes(KycController.ReadScope);
        if (builder.Configuration["OpenIddict:Issuer"] is { Length: > 0 } issuer)
        {
            options.SetIssuer(issuer);
        }
        if (builder.Configuration["OpenIddict:SigningCertificatePath"] is { Length: > 0 } signingCertificatePath)
        {
            var password = builder.Configuration["OpenIddict:CertificatePassword"];
            options.AddSigningCertificate(X509CertificateLoader.LoadPkcs12FromFile(
                signingCertificatePath, password, X509KeyStorageFlags.EphemeralKeySet));
            options.AddEncryptionCertificate(X509CertificateLoader.LoadPkcs12FromFile(
                builder.Configuration["OpenIddict:EncryptionCertificatePath"]!, password, X509KeyStorageFlags.EphemeralKeySet));
        }
        else if (builder.Environment.IsDevelopment())
        {
            options.AddDevelopmentSigningCertificate();
            options.AddDevelopmentEncryptionCertificate();
        }
    })
    .AddValidation(options =>
    {
        options.UseLocalServer();
        options.UseAspNetCore();
        options.AddAudiences(KycController.Audience);
        options.EnableTokenEntryValidation();
    });

builder.Services.AddOptions<OpenIddictServerOptions>().Configure<IConfiguration>((options, configuration) =>
{
    if (!string.IsNullOrWhiteSpace(configuration[GatewayIntrospectionClient.SecretKey]))
    {
        options.IntrospectionEndpointUris.Add(new Uri("/connect/introspect", UriKind.Relative));
    }
});

var app = builder.Build();

var gatewaySecret = app.Configuration[GatewayIntrospectionClient.SecretKey];
if (!string.IsNullOrWhiteSpace(gatewaySecret))
{
    await GatewayIntrospectionClient.EnsureRegisteredAsync(app.Services, gatewaySecret);
}

app.UseAuthentication();
app.UseAuthorization();


app.MapHealthChecks("/health/public", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapControllers();
app.MapRazorPages();
if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("ConsentBrowserDemo"))
{
    await ConsentBrowserDemo.MapAsync(app);
}

app.Run();

public partial class Program { }
