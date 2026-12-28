using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace RevolutReplica.Gateway.IntegrationTests;

public class GatewayRoutingTests : IAsyncLifetime
{
    private WebApplication downstream = null!;
    private WebApplicationFactory<Program> gateway = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var downstreamBuilder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(GatewayRoutingTests).Assembly.FullName,
            EnvironmentName = "Testing"
        });
        downstreamBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        downstream = downstreamBuilder.Build();
        downstream.MapPost("/api/v1/auth/{operation}", async (HttpContext context, string operation) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            await context.Response.WriteAsJsonAsync(new ForwardedRequest(
                operation, context.Request.QueryString.Value, body, context.Request.Headers["X-Test-Request"].ToString()));
        });
        await downstream.StartAsync();

        var address = downstream.Urls.Single();
        gateway = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ReverseProxy:Clusters:identity:Destinations:identity-api:Address"] = address
                }));
        });
        client = gateway.CreateClient();
    }

    [Theory]
    [InlineData("register")]
    [InlineData("login")]
    public async Task PostIsForwardedToIdentityWithRequestAndResponse(string operation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/{operation}?source=test");
        request.Headers.Add("X-Test-Request", "correlation-123");
        request.Content = new StringContent("{\"example\":true}", Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var forwarded = await response.Content.ReadFromJsonAsync<ForwardedRequest>();
        Assert.NotNull(forwarded);
        Assert.Equal(operation, forwarded.Operation);
        Assert.Equal("?source=test", forwarded.Query);
        Assert.Equal("{\"example\":true}", forwarded.Body);
        Assert.Equal("correlation-123", forwarded.TestHeader);
    }

    [Theory]
    [InlineData("/api/v1/auth/kyc")]
    [InlineData("/api/v1/accounts")]
    [InlineData("/api/v1/auth/register/extra")]
    public async Task OtherPathsAreNotProxied(string path)
    {
        using var response = await client.PostAsync(path, content: null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("register")]
    [InlineData("login")]
    public async Task AuthenticationRoutesDoNotForwardGet(string operation)
    {
        using var response = await client.GetAsync($"/api/v1/auth/{operation}");
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [Fact]
    public async Task GatewayHealthRemainsAvailable()
    {
        using var response = await client.GetAsync("/health/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (gateway is not null)
        {
            await gateway.DisposeAsync();
        }
        if (downstream is not null)
        {
            await downstream.DisposeAsync();
        }
    }

    public sealed record ForwardedRequest(string Operation, string? Query, string Body, string TestHeader);
}
