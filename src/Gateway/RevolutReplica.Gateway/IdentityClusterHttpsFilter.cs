using Yarp.ReverseProxy.Configuration;

namespace RevolutReplica.Gateway;

internal sealed class IdentityClusterHttpsFilter : IProxyConfigFilter
{
    public ValueTask<ClusterConfig> ConfigureClusterAsync(ClusterConfig cluster, CancellationToken cancellationToken)
    {
        if (string.Equals(cluster.ClusterId, "identity", StringComparison.OrdinalIgnoreCase) && cluster.Destinations is not null)
        {
            foreach (var destination in cluster.Destinations.Values)
            {
                if (!Uri.TryCreate(destination.Address, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException("Identity proxy destinations must use HTTPS.");
                }
            }
        }

        return ValueTask.FromResult(cluster);
    }

    public ValueTask<RouteConfig> ConfigureRouteAsync(RouteConfig route, ClusterConfig? cluster, CancellationToken cancellationToken)
        => ValueTask.FromResult(route);
}
