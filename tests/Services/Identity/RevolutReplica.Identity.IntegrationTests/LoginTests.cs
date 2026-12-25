using System.Net;
using System.Net.Http.Json;
using RevolutReplica.Identity.Api.Endpoints.Authentication;

namespace RevolutReplica.Identity.IntegrationTests;

public class LoginTests
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ValidPassword = "TestPassword123!";

    [Fact]
    public async Task LoginAcceptsValidCredentials()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);

        using var response = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = ValidPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WrongPasswordAndUnknownUserHaveSameResponse()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var unknownEmail = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);

        using var wrongPassword = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = "WrongPassword123!" });
        using var unknownUser = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = unknownEmail, Password = "WrongPassword123!" });

        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(), await unknownUser.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("", ValidPassword)]
    [InlineData("   ", ValidPassword)]
    [InlineData("user@example.com", "")]
    [InlineData("user@example.com", "   ")]
    public async Task LoginRejectsMissingCredentials(string email, string password)
    {
        await using var test = new IdentityTestSession();
        using var response = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task LoginRejectsLockedOutUserEvenWithCorrectPassword()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, ValidPassword);
        var lockout = await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));
        Assert.True(lockout.Succeeded);
        Assert.True(await test.Users.IsLockedOutAsync(user));

        using var response = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = ValidPassword });

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
