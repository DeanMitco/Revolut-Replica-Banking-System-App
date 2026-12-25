using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using RevolutReplica.Identity.Api.Infrastructure;
using RevolutReplica.Identity.Api.Domain;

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
builder.Services.AddControllers();
builder.Services.AddOpenIddict()
    .AddCore(options =>
    {
        options.UseEntityFrameworkCore()
               .UseDbContext<IdentityAppDbContext>();
    });

var app = builder.Build();

// Liveness only; database and broker readiness are added with their integrations.
app.MapHealthChecks("/health/public");
app.MapControllers();

app.Run();

public partial class Program { }
