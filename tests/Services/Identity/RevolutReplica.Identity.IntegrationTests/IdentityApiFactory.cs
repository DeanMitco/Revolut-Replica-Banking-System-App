using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace RevolutReplica.Identity.IntegrationTests
{
    public class IdentityApiFactory : WebApplicationFactory<Program>
    {
        override protected void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration(configuration =>
            {
               Dictionary<string, string?> testSettings = new Dictionary<string, string?>
                {
                    { "ConnectionStrings:identity_vault", IdentityTestDatabase.ConnectionString },
                    { "OpenIddict:GatewayClientSecret", null }
                };

                configuration.AddInMemoryCollection(testSettings);
            });
        }
    }
}
