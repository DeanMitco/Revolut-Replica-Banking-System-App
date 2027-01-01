using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Yarp.ReverseProxy.Forwarder;

namespace RevolutReplica.Gateway.IntegrationTests;

public class GatewayRoutingTests : IAsyncLifetime
{
    private WebApplication downstream = null!;
    private WebApplicationFactory<Program> gateway = null!;
    private HttpClient client = null!;
    private X509Certificate2 certificate = null!;
    private const string GatewaySecret = "gateway-secret-for-integration-tests";
    private string? forwardedAuthorization;
    private int introspectionCalls;

    public async Task InitializeAsync()
    {
        var downstreamBuilder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(GatewayRoutingTests).Assembly.FullName,
            EnvironmentName = "Testing"
        });
        using var key = RSA.Create(2048);
        var certificateRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var temporaryCertificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        certificate = X509CertificateLoader.LoadPkcs12(temporaryCertificate.Export(X509ContentType.Pkcs12), null);
        downstreamBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        downstream = downstreamBuilder.Build();
        downstream.MapPost("/api/v1/auth/{operation}", async (HttpContext context, string operation) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            await context.Response.WriteAsJsonAsync(new ForwardedRequest(
                operation, context.Request.QueryString.Value, body, context.Request.Headers["X-Test-Request"].ToString()));
        });
        downstream.MapGet("/.well-known/openid-configuration", (HttpRequest request) =>
        {
            var issuer = $"https://{request.Host}/";
            return Results.Json(new
            {
                issuer, jwks_uri = issuer + ".well-known/jwks", introspection_endpoint = issuer + "connect/introspect",
                introspection_endpoint_auth_methods_supported = new[] { "client_secret_basic" }
            });
        });
        var publicKey = key.ExportParameters(false);
        downstream.MapGet("/.well-known/jwks", () => Results.Json(new
        {
            keys = new[] { new { kty = "RSA", use = "sig", kid = "test-key",
                n = WebEncoders.Base64UrlEncode(publicKey.Modulus!), e = WebEncoders.Base64UrlEncode(publicKey.Exponent!) } }
        }));
        downstream.MapPost("/connect/introspect", async (HttpRequest request) =>
        {
            Interlocked.Increment(ref introspectionCalls);
            var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes("identity-api:" + GatewaySecret));
            if (request.Headers.Authorization != "Basic " + credentials)
            {
                return Results.Json(new { error = "invalid_client" }, statusCode: 401);
            }

            var token = (await request.ReadFormAsync())["token"].ToString();
            if (token is not ("valid" or "missing-scope" or "wrong-audience"))
            {
                return Results.Json(new { active = false });
            }

            return Results.Json(new
            {
                active = true, iss = $"https://{request.Host}/", sub = "test-user",
                aud = token == "wrong-audience" ? "another-api" : "identity-api",
                scope = token == "missing-scope" ? "openid kyc.read.extra" : "openid kyc.read",
                token_usage = "access_token", token_type = "Bearer"
            });
        });
        downstream.MapGet("/api/v1/kyc/me", (HttpRequest request) =>
        {
            forwardedAuthorization = request.Headers.Authorization.ToString();
            return Results.Json(new { status = "Pending" });
        });
        await downstream.StartAsync();

        var address = downstream.Urls.Single();
        gateway = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["OpenIddict:Issuer"] = address + "/",
                    ["OpenIddict:GatewayClientSecret"] = GatewaySecret,
                    ["ReverseProxy:Clusters:identity:Destinations:identity-api:Address"] = address
                }));
            builder.ConfigureServices(services =>
            {
                services.AddOpenIddict().AddValidation(validation => validation.UseSystemNetHttp()
                    .ConfigureHttpClientHandler(handler => handler.ServerCertificateCustomValidationCallback =
                        (_, remote, _, _) => certificate.Equals(remote)));
                services.AddSingleton<IForwarderHttpClientFactory>(new TestForwarderHttpClientFactory(certificate));
            });
        });
        client = gateway.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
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
    public async Task ValidKycTokenIsIntrospectedAndForwardedToIdentity()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kyc/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "valid");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Pending", (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["status"]);
        Assert.Equal("Bearer valid", forwardedAuthorization);
        Assert.Equal(1, introspectionCalls);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("inactive", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-audience", HttpStatusCode.Unauthorized)]
    [InlineData("missing-scope", HttpStatusCode.Forbidden)]
    public async Task GatewayRejectsUnauthorizedKycBeforeProxying(string? token, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kyc/me");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(forwardedAuthorization);
        Assert.Equal(token is null ? 0 : 1, introspectionCalls);
    }

    [Theory]
    [InlineData("http://localhost/api/v1/kyc/me", HttpStatusCode.BadRequest)]
    [InlineData("https://localhost/api/v1/kyc/me?access_token=valid", HttpStatusCode.Unauthorized)]
    public async Task KycRequiresHttpsAndAnAuthorizationHeader(string url, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (request.RequestUri!.Scheme == Uri.UriSchemeHttp)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "valid");
        }
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(forwardedAuthorization);
        Assert.Equal(0, introspectionCalls);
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
        certificate?.Dispose();
    }

    public sealed record ForwardedRequest(string Operation, string? Query, string Body, string TestHeader);

    private sealed class TestForwarderHttpClientFactory(X509Certificate2 certificate) : ForwarderHttpClientFactory
    {
        protected override void ConfigureHandler(ForwarderHttpClientContext context, SocketsHttpHandler handler)
        {
            base.ConfigureHandler(context, handler);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, remote, _, _) => certificate.Equals(remote);
        }
    }
}
