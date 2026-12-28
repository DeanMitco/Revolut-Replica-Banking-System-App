using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using RevolutReplica.Identity.Api.Infrastructure;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.IntegrationTests;

public class OpenIddictAuthorizationRequestTests : IAsyncLifetime
{
    private const string RedirectUri = "http://127.0.0.1:49152/callback";
    private IdentityApiFactory factory = null!;
    private IServiceScope scope = null!;
    private IOpenIddictApplicationManager applications = null!;
    private object? registeredApplication;
    private HttpClient client = null!;
    private string clientId = null!;

    public async Task InitializeAsync()
    {
        factory = new IdentityApiFactory();
        scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityAppDbContext>();
        var connection = db.Database.GetDbConnection();
        Assert.Equal("(localdb)\\MSSQLLocalDB", connection.DataSource);
        Assert.Equal("RevolutReplica.Identity.Tests", connection.Database);

        applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        clientId = $"integration-test-{Guid.NewGuid():N}";
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Explicit,
            DisplayName = "Temporary integration test client"
        };
        descriptor.RedirectUris.Add(new Uri(RedirectUri));
        descriptor.Permissions.Add(Permissions.Endpoints.Authorization);
        descriptor.Permissions.Add(Permissions.Endpoints.Token);
        descriptor.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
        descriptor.Permissions.Add(Permissions.ResponseTypes.Code);
        registeredApplication = await applications.CreateAsync(descriptor);

        client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost:7001"),
            AllowAutoRedirect = false
        });
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("plain")]
    public async Task AuthorizationRejectsMissingOrPlainPkce(string scenario)
    {
        var parameters = RequestParameters(clientId, RedirectUri);
        if (scenario == "plain")
        {
            parameters["code_challenge"] = new string('A', 43);
            parameters["code_challenge_method"] = "plain";
        }

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        await AssertAuthorizationError(response, "code_challenge");
    }

    [Fact]
    public async Task AuthorizationRejectsUnknownClientWithoutRedirecting()
    {
        var parameters = RequestParameters($"unknown-{Guid.NewGuid():N}", RedirectUri);
        AddS256(parameters);

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await AssertAuthorizationError(response, "client_id");
    }

    [Fact]
    public async Task AuthorizationRejectsUnregisteredRedirectWithoutRedirecting()
    {
        var parameters = RequestParameters(clientId, "https://example.com/unregistered");
        AddS256(parameters);

        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await AssertAuthorizationError(response, "redirect_uri");
    }

    private static Dictionary<string, string?> RequestParameters(string client, string redirectUri) => new()
    {
        ["client_id"] = client,
        ["response_type"] = "code",
        ["redirect_uri"] = redirectUri,
        ["scope"] = "openid",
        ["state"] = "test-state"
    };

    private static void AddS256(Dictionary<string, string?> parameters)
    {
        parameters["code_challenge"] = new string('A', 43);
        parameters["code_challenge_method"] = "S256";
    }

    private static async Task AssertAuthorizationError(HttpResponseMessage response, string expectedParameter)
    {
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.NotNull(response.Headers.Location);
            Assert.Equal(RedirectUri, response.Headers.Location.GetLeftPart(UriPartial.Path));
            var query = QueryHelpers.ParseQuery(response.Headers.Location.Query);
            Assert.True(query.ContainsKey("error"));
            Assert.False(query.ContainsKey("code"));
            Assert.Contains(expectedParameter, query["error_description"].ToString(), StringComparison.OrdinalIgnoreCase);
            return;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedParameter, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"code\":", body, StringComparison.OrdinalIgnoreCase);
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (registeredApplication is not null)
            {
                await applications.DeleteAsync(registeredApplication);
            }
        }
        finally
        {
            client?.Dispose();
            scope?.Dispose();
            if (factory is not null)
            {
                await factory.DisposeAsync();
            }
        }
    }
}
