using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using RevolutReplica.Identity.Api.Endpoints.Authentication;

namespace RevolutReplica.Identity.IntegrationTests;

public class RegistrationValidationTests
{
    private const string RegistrationPath = "/api/v1/auth/register";
    private const string ValidPassword = "TestPassword123!";

    [Theory]
    [InlineData("   ", ValidPassword)]
    [InlineData("placeholder", "   ")]
    public async Task RegistrationRejectsWhitespaceOnlyInputs(string email, string password)
    {
        await using var test = new IdentityTestSession();
        var uniqueEmail = test.NewEmail();
        var request = new RegisterRequest
        {
            Email = email == "placeholder" ? uniqueEmail : email,
            Password = password
        };

        using var response = await test.Client.PostAsJsonAsync(RegistrationPath, request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await test.Users.FindByEmailAsync(uniqueEmail));
    }

    [Fact]
    public async Task RegistrationRejectsInvalidEmailFormat()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail(valid: false);

        using var response = await test.Client.PostAsJsonAsync(RegistrationPath,
            new RegisterRequest { Email = email, Password = ValidPassword });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await test.Users.FindByEmailAsync(email));
    }

    [Fact]
    public async Task RegistrationRejectsDuplicateEmail()
    {
        await using var test = new IdentityTestSession();
        var email = test.NewEmail();
        var request = new RegisterRequest { Email = email, Password = ValidPassword };

        using var first = await test.Client.PostAsJsonAsync(RegistrationPath, request);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await test.Client.PostAsJsonAsync(RegistrationPath, request);

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var errors = await second.Content.ReadFromJsonAsync<IdentityError[]>();
        Assert.NotNull(errors);
        Assert.Contains(errors, error => error.Code == "DuplicateUserName");
    }
}
