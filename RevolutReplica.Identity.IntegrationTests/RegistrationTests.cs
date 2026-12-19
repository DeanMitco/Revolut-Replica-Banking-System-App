using System.Net;

namespace RevolutReplica.Identity.IntegrationTests;

public class RegistrationTests
{
    [Fact]
    public void TestRegistration()
    {
        IdentityApiFactory factory = new IdentityApiFactory();

        HttpClient client = factory.CreateClient();

        var registerRequest = new RevolutReplica.Identity.Api.Endpoints.Authentication.RegisterRequest
        {
            Email = "test@example.com",
            Password = "Password123!"
        };

        var response = client.PostAsJsonAsync("/api/v1/auth/register", registerRequest).Result;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        registerRequest = new RevolutReplica.Identity.Api.Endpoints.Authentication.RegisterRequest
        {
            Email = "",
            Password = "TestPassword123!"
        };
        response = client.PostAsJsonAsync("/api/v1/auth/register", registerRequest).Result;
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        registerRequest = new RevolutReplica.Identity.Api.Endpoints.Authentication.RegisterRequest
        {
            Email = "test@example.com",
            Password = "123"
        };
        response = client.PostAsJsonAsync("/api/v1/auth/register", registerRequest).Result;
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
