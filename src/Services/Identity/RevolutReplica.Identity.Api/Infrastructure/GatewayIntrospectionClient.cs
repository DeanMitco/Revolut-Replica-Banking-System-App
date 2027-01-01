using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OpenIddict.Abstractions;
using RevolutReplica.Identity.Api.Endpoints.Kyc;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.Api.Infrastructure;

internal static class GatewayIntrospectionClient
{
    public const string SecretKey = "OpenIddict:GatewayClientSecret";

    public static async Task EnsureRegisteredAsync(IServiceProvider services, string secret)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityAppDbContext>();
        var clients = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        // Serialize provisioning across Identity instances and schema migrations.
        await db.Database.OpenConnectionAsync();
        await using var databaseLock = await db.GetService<IHistoryRepository>().AcquireDatabaseLockAsync();
        var client = await clients.FindByClientIdAsync(KycController.Audience);
        if (client is null)
        {
            await clients.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = KycController.Audience,
                DisplayName = "Identity API Gateway",
                ClientType = ClientTypes.Confidential,
                ClientSecret = secret,
                Permissions = { Permissions.Endpoints.Introspection }
            });
            return;
        }

        var permissions = await clients.GetPermissionsAsync(client);
        if (!await clients.HasClientTypeAsync(client, ClientTypes.Confidential) ||
            !permissions.SequenceEqual([Permissions.Endpoints.Introspection]))
        {
            throw new InvalidOperationException($"Client ID '{KycController.Audience}' must belong to the confidential introspection client.");
        }

        if (!await clients.ValidateClientSecretAsync(client, secret))
        {
            await clients.UpdateAsync(client, secret);
        }
    }
}
