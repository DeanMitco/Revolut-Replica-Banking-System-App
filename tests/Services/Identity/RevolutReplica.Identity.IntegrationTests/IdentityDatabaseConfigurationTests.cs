using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace RevolutReplica.Identity.IntegrationTests;

public class IdentityDatabaseConfigurationTests
{
    [Fact]
    public void TestDatabaseConfiguration()
    {
        IdentityApiFactory factory = new IdentityApiFactory();

        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RevolutReplica.Identity.Api.Infrastructure.IdentityAppDbContext>();

        Assert.Equal("(localdb)\\MSSQLLocalDB", dbContext.Database.GetDbConnection().DataSource);
        Assert.Equal("RevolutReplica.Identity.Tests", dbContext.Database.GetDbConnection().Database);
    }
}
