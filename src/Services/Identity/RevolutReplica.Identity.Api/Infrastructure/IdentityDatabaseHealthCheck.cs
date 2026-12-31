using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace RevolutReplica.Identity.Api.Infrastructure;

public sealed class IdentityDatabaseHealthCheck(IdentityAppDbContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        return await database.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Identity database is unavailable.");
    }
}
