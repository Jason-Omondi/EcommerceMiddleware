using System.Text.Json;
using EcommerceMiddleware.Config;

namespace EcommerceMiddleware.Services.Catalog
{
    /// <summary>
    /// One immutable copy of the catalog: the product list plus the finished JSON responses,
    /// serialised once per refresh instead of once per request.
    /// </summary>
    public sealed class CatalogSnapshot
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        public IReadOnlyList<Product> Products { get; }
        public byte[] ListJson { get; }
        public IReadOnlyDictionary<string, byte[]> ProductJsonByKey { get; }
        public DateTime LoadedAtUtc { get; }

        public CatalogSnapshot(IReadOnlyList<Product> products, DateTime loadedAtUtc)
        {
            Products = products;
            LoadedAtUtc = loadedAtUtc;
            ListJson = JsonSerializer.SerializeToUtf8Bytes(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS, "Products retrieved successfully", null, products, true), Web);
            ProductJsonByKey = products
                .GroupBy(p => Key(p.DataSource, p.ProductId))
                .ToDictionary(g => g.Key, g => JsonSerializer.SerializeToUtf8Bytes(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS, "Product retrieved successfully", null, g.First(), true), Web),
                    StringComparer.OrdinalIgnoreCase);
        }

        public static string Key(string? vendor, string? productId) => $"{vendor}:{productId}";
    }

    /// <summary>Holds the current catalog. Requests only ever read it; the refresh service replaces it.</summary>
    public sealed class CatalogStore
    {
        private readonly TaskCompletionSource _firstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile CatalogSnapshot? _current;

        public CatalogSnapshot? Current => _current;

        public void Publish(CatalogSnapshot snapshot)
        {
            _current = snapshot;
            _firstLoad.TrySetResult();
        }

        /// <summary>Right after startup the first load may still be running; wait for it briefly.</summary>
        public async Task<CatalogSnapshot?> GetAsync(TimeSpan maxWait, CancellationToken ct)
        {
            if (_current != null) return _current;
            try { await _firstLoad.Task.WaitAsync(maxWait, ct); }
            catch (TimeoutException) { }
            return _current;
        }
    }
}
