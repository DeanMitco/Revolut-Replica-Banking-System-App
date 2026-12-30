using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace RevolutReplica.Identity.IntegrationTests;

public class IdentityDatabaseConfigurationTests
{
    [Fact]
    public void TestDatabaseConfiguration()
    {
        using IdentityApiFactory factory = new();

        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RevolutReplica.Identity.Api.Infrastructure.IdentityAppDbContext>();

        IdentityTestDatabase.VerifyTarget(dbContext.Database.GetDbConnection());
    }
}
