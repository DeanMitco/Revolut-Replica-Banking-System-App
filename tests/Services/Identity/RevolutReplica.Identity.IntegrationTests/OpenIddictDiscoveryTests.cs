using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace RevolutReplica.Identity.IntegrationTests;

public class OpenIddictDiscoveryTests
{
    [Fact]
    public async Task DiscoveryAdvertisesAuthorizationCodeAndS256()
    {
        using var factory = new IdentityApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost:7001")
        });

        using var response = await client.GetAsync("/.well-known/openid-configuration");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var metadata = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("https://localhost:7001/", metadata.GetProperty("issuer").GetString());
        Assert.Equal("https://localhost:7001/connect/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://localhost:7001/connect/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Contains(metadata.GetProperty("grant_types_supported").EnumerateArray(),
            value => value.GetString() == "authorization_code");
        var methods = metadata.GetProperty("code_challenge_methods_supported").EnumerateArray()
            .Select(value => value.GetString()).ToArray();
        Assert.Equal(new[] { "S256" }, methods);

        var options = factory.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;
        Assert.True(options.RequireProofKeyForCodeExchange);
        Assert.DoesNotContain("plain", options.CodeChallengeMethods);
    }
}
