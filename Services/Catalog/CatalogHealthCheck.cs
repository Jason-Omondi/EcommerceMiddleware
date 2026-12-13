using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EcommerceMiddleware.Services.Catalog
{
    /// <summary>Degraded (still HTTP 200) until the first catalog load, or when the catalog is over an hour old.</summary>
    public sealed class CatalogHealthCheck(CatalogStore store) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        {
            var current = store.Current;
            if (current == null)
                return Task.FromResult(HealthCheckResult.Degraded("Catalog not loaded yet."));
            if (DateTime.UtcNow - current.LoadedAtUtc > TimeSpan.FromHours(1))
                return Task.FromResult(HealthCheckResult.Degraded($"Catalog is stale (loaded {current.LoadedAtUtc:u})."));
            return Task.FromResult(HealthCheckResult.Healthy());
        }
    }
}
