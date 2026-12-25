using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Endpoints.Authentication;
using RevolutReplica.Identity.Api.Infrastructure;

namespace RevolutReplica.Identity.IntegrationTests;

public class RegistrationTests
{
    [Fact]
    public async Task TestRegistrationCompleteData()
    {
        using var factory = new IdentityApiFactory();
        using var scope = factory.Services.CreateScope();

        VerifyTestDatabase(scope.ServiceProvider);
        using var client = factory.CreateClient();

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var request = new RegisterRequest
        {
            Email = $"test-{Guid.NewGuid():N}@example.com",
            Password = "Password123!"
        };

        try
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/register", request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var user = await userManager.FindByEmailAsync(request.Email);
            Assert.NotNull(user);
            Assert.Equal(KycStatus.Pending, user.KycStatus);
            Assert.False(string.IsNullOrEmpty(user.PasswordHash));
            Assert.True(await userManager.CheckPasswordAsync(user, request.Password));
        }
        finally
        {
            // Only remove the uniquely named user created by this test.
            var createdUser = await userManager.FindByEmailAsync(request.Email);
            if (createdUser is not null)
            {
                var deletion = await userManager.DeleteAsync(createdUser);
                Assert.True(deletion.Succeeded, "The test user could not be removed.");
            }
        }
    }

    [Fact]
    public async Task TestRegistrationInvalidEmail()
    {
        using var factory = new IdentityApiFactory();
        using var scope = factory.Services.CreateScope();

        VerifyTestDatabase(scope.ServiceProvider);
        using var client = factory.CreateClient();
        var request = new RegisterRequest
        {
            Email = "",
            Password = "TestPassword123!"
        };

        var response = await client.PostAsJsonAsync("/api/v1/auth/register", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TestRegistrationInvalidPassword()
    {
        using var factory = new IdentityApiFactory();
        using var scope = factory.Services.CreateScope();
        VerifyTestDatabase(scope.ServiceProvider);
        using var client = factory.CreateClient();
        var request = new RegisterRequest
        {
            Email = $"test-{Guid.NewGuid():N}@example.com",
            Password = "123"
        };

        var response = await client.PostAsJsonAsync("/api/v1/auth/register", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await response.Content.ReadFromJsonAsync<IdentityError[]>();
        Assert.NotNull(errors);
        Assert.Contains(errors, error => error.Code == "PasswordTooShort");

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await userManager.FindByEmailAsync(request.Email));
    }

    private static void VerifyTestDatabase(IServiceProvider services)
    {
        var dbContext = services.GetRequiredService<IdentityAppDbContext>();
        var connection = dbContext.Database.GetDbConnection();
        Assert.Equal("(localdb)\\MSSQLLocalDB", connection.DataSource);
        Assert.Equal("RevolutReplica.Identity.Tests", connection.Database);
    }
}
