using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Infrastructure;

namespace RevolutReplica.Identity.IntegrationTests;

// Every session checks the target before sending requests or touching test users.
internal sealed class IdentityTestSession : IAsyncDisposable
{
    private readonly IdentityApiFactory factory;
    private readonly IServiceScope scope;
    private readonly List<string> testEmails = [];

    public HttpClient Client { get; }
    public UserManager<ApplicationUser> Users { get; }

    public IdentityTestSession()
    {
        factory = new IdentityApiFactory();
        scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<IdentityAppDbContext>();
        var connection = db.Database.GetDbConnection();
        Assert.Equal("(localdb)\\MSSQLLocalDB", connection.DataSource);
        Assert.Equal("RevolutReplica.Identity.Tests", connection.Database);

        Users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Client = factory.CreateClient();
    }

    public string NewEmail(bool valid = true)
    {
        var email = valid
            ? $"test-{Guid.NewGuid():N}@example.com"
            : $"test-{Guid.NewGuid():N}.example.com";
        testEmails.Add(email);
        return email;
    }

    public async Task<ApplicationUser> CreateUserAsync(string email, string password)
    {
        var user = new ApplicationUser { UserName = email, Email = email };
        var result = await Users.CreateAsync(user, password);
        Assert.True(result.Succeeded, "Unable to create the isolated test user.");
        return user;
    }

    public HttpClient CreateBrowserClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost:7001"),
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Login attempts update the user in another scope. Reload it here so
            // Identity sees the current concurrency stamp before deletion.
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupUsers = cleanupScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var email in testEmails)
            {
                var user = await cleanupUsers.FindByEmailAsync(email);
                if (user is not null)
                {
                    var result = await cleanupUsers.DeleteAsync(user);
                    Assert.True(result.Succeeded, "Unable to remove the test user.");
                }
            }
        }
        finally
        {
            Client.Dispose();
            scope.Dispose();
            await factory.DisposeAsync();
        }
    }
}
