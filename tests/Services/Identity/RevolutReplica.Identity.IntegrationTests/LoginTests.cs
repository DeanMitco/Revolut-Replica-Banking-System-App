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

    [Fact]
    public async Task LockedOutAndUnknownUsersHaveSameResponse()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var user = await test.CreateUserAsync(email, ValidPassword);
        var lockout = await test.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));
        Assert.True(lockout.Succeeded);
        Assert.True(await test.Users.IsLockedOutAsync(user));

        using var locked = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = ValidPassword });
        using var unknown = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = test.NewEmail(), Password = ValidPassword });

        Assert.Equal(HttpStatusCode.BadRequest, locked.StatusCode);
        Assert.Equal(unknown.StatusCode, locked.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await locked.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RepeatedWrongPasswordsLockOutUser()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        await test.CreateUserAsync(email, ValidPassword);

        var maxAttempts = test.Users.Options.Lockout.MaxFailedAccessAttempts;
        Assert.True(maxAttempts > 0);
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            using var failed = await test.Client.PostAsJsonAsync(LoginPath,
                new LoginRequest { Email = email, Password = "WrongPassword123!" });
            Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        }

        using var correctPassword = await test.Client.PostAsJsonAsync(LoginPath,
            new LoginRequest { Email = email, Password = ValidPassword });
        Assert.Equal(HttpStatusCode.BadRequest, correctPassword.StatusCode);
    }
}
