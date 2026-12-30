using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using RevolutReplica.Identity.Api.Infrastructure;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Development;
using OpenIddict.Abstractions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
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
        if (builder.Environment.IsDevelopment())
        {
            options.AddDevelopmentSigningCertificate();
            options.AddDevelopmentEncryptionCertificate();
        }
    });

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();


// Liveness only; database and broker readiness are added with their integrations.
app.MapHealthChecks("/health/public");
app.MapControllers();
app.MapRazorPages();
if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("ConsentBrowserDemo"))
{
    await ConsentBrowserDemo.MapAsync(app);
}

app.Run();

public partial class Program { }
