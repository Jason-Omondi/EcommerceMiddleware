namespace EcommerceMiddleware.Services.Catalog
{
    /// <summary>
    /// Rebuilds the catalog from the suppliers. Exactly one refresh runs at a time, no matter how much
    /// traffic there is, so suppliers see one call per refresh instead of one per visitor (no stampede).
    /// If a supplier fails, its products from the previous refresh are kept.
    /// </summary>
    public sealed class CatalogUpdater
    {
        private readonly CatalogStore _store;
        private readonly VendorCatalogClient _vendors;
        private readonly ILogger<CatalogUpdater> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public CatalogUpdater(CatalogStore store, VendorCatalogClient vendors, ILogger<CatalogUpdater> logger)
        {
            _store = store;
            _vendors = vendors;
            _logger = logger;
        }

        public async Task RefreshAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            try
            {
                var previous = _store.Current;
                var tasks = _vendors.Vendors.ToDictionary(v => v.Key, v => v.Value(ct)); // all suppliers in parallel
                var products = new List<Product>();
                var failed = 0;

                foreach (var (vendor, task) in tasks)
                {
                    try
                    {
                        products.AddRange(await task);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        failed++;
                        var kept = previous?.Products.Where(p => p.DataSource == vendor).ToList() ?? new List<Product>();
                        products.AddRange(kept);
                        _logger.LogWarning(ex, "Supplier {Vendor} failed; keeping {Count} products from the last good refresh", vendor, kept.Count);
                    }
                }

                if (failed == tasks.Count && previous != null)
                {
                    _logger.LogError("Every supplier failed; still serving the catalog from {LoadedAt:u}", previous.LoadedAtUtc);
                    return;
                }

                _store.Publish(new CatalogSnapshot(products, DateTime.UtcNow));
                _logger.LogInformation("Catalog refreshed: {Count} products ({Failed} supplier(s) failed)", products.Count, failed);
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    /// <summary>Refreshes the catalog at startup and then every Catalog:RefreshMinutes (default 10).</summary>
    public sealed class CatalogRefreshService : BackgroundService
    {
        private readonly CatalogUpdater _updater;
        private readonly TimeSpan _interval;
        private readonly ILogger<CatalogRefreshService> _logger;

        public CatalogRefreshService(CatalogUpdater updater, IConfiguration configuration, ILogger<CatalogRefreshService> logger)
        {
            _updater = updater;
            _logger = logger;
            _interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Catalog:RefreshMinutes", 10)));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(_interval);
            do
            {
                try
                {
                    await _updater.RefreshAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Catalog refresh failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
