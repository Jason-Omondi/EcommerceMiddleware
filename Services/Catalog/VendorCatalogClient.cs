using System.Globalization;
using System.Text.Json;

namespace EcommerceMiddleware.Services.Catalog
{
    /// <summary>
    /// Fetches and normalises products from the supplier APIs. Each supplier is fetched independently,
    /// so one failing supplier doesn't take the others down.
    /// </summary>
    public sealed class VendorCatalogClient
    {
        public const string HttpClientName = "vendors";

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;

        public VendorCatalogClient(IHttpClientFactory httpClientFactory, IConfiguration configuration)
        {
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
        }

        /// <summary>Supplier name → fetch function. Names match <see cref="Product.DataSource"/>.</summary>
        public IReadOnlyDictionary<string, Func<CancellationToken, Task<List<Product>>>> Vendors => new Dictionary<string, Func<CancellationToken, Task<List<Product>>>>
        {
            ["FakeStore"] = FetchFakeStoreAsync,
            ["DummyJson"] = FetchDummyJsonAsync,
        };

        private decimal UsdToKes =>
            decimal.Parse(_configuration["CurrencySettings:UsdToKesRate"] ?? "140", CultureInfo.InvariantCulture);

        private async Task<JsonDocument> GetJsonAsync(string configKey, CancellationToken ct)
        {
            var url = _configuration[configKey];
            if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException($"{configKey} is not configured.");
            var client = _httpClientFactory.CreateClient(HttpClientName);
            await using var stream = await client.GetStreamAsync(url, ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }

        private async Task<List<Product>> FetchFakeStoreAsync(CancellationToken ct)
        {
            using var doc = await GetJsonAsync("ExternalApis:FakeStoreApiUrl", ct);
            var rate = UsdToKes;
            return doc.RootElement.EnumerateArray().Select(p => new Product
            {
                ProductId = p.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture),
                Name = p.GetProperty("title").GetString() ?? string.Empty,
                Description = p.GetProperty("description").GetString() ?? string.Empty,
                Price = p.GetProperty("price").GetDecimal() * rate,
                Category = p.GetProperty("category").GetString() ?? string.Empty,
                ImageUrl = p.GetProperty("image").GetString() ?? string.Empty,
                Rating = p.GetProperty("rating").GetProperty("rate").GetDouble(),
                RatingCount = p.GetProperty("rating").GetProperty("count").GetInt32(),
                DataSource = "FakeStore"
            }).ToList();
        }

        private async Task<List<Product>> FetchDummyJsonAsync(CancellationToken ct)
        {
            using var doc = await GetJsonAsync("ExternalApis:DummyJsonApiUrl", ct);
            var rate = UsdToKes;
            var products = new List<Product>();

            foreach (var p in doc.RootElement.GetProperty("products").EnumerateArray())
            {
                string Str(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
                decimal Dec(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
                DateTime Date(JsonElement e, string name) =>
                    e.TryGetProperty(name, out var v) && DateTime.TryParse(v.GetString() ?? string.Empty, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d : default;

                var reviews = p.TryGetProperty("reviews", out var reviewsEl)
                    ? reviewsEl.EnumerateArray().Select(r => new Review
                    {
                        Rating = r.TryGetProperty("rating", out var rr) ? rr.GetInt32() : 0,
                        Comment = r.TryGetProperty("comment", out var rc) ? rc.GetString() ?? string.Empty : string.Empty,
                        Date = Date(r, "date"),
                        ReviewerName = r.TryGetProperty("reviewerName", out var rn) ? rn.GetString() ?? string.Empty : string.Empty,
                        // Reviewer emails are personal data: never passed on to shoppers.
                        ReviewerEmail = string.Empty
                    }).ToList()
                    : new List<Review>();

                var dims = p.TryGetProperty("dimensions", out var d) ? d : default;
                var meta = p.TryGetProperty("meta", out var m) ? m : default;

                products.Add(new Product
                {
                    ProductId = p.TryGetProperty("id", out var id) ? id.GetInt32().ToString(CultureInfo.InvariantCulture) : string.Empty,
                    Name = Str("title"),
                    Description = Str("description"),
                    Price = Dec(p, "price") * rate,
                    Category = Str("category"),
                    ImageUrl = Str("thumbnail"),
                    Rating = p.TryGetProperty("rating", out var rating) ? rating.GetDouble() : 0,
                    RatingCount = reviews.Count,
                    DataSource = "DummyJson",
                    DiscountPercentage = Dec(p, "discountPercentage"),
                    Stock = p.TryGetProperty("stock", out var stock) ? stock.GetInt32() : 0,
                    Tags = p.TryGetProperty("tags", out var tags) ? tags.EnumerateArray().Select(t => t.GetString() ?? "").ToList() : new List<string>(),
                    Brand = Str("brand"),
                    SKU = Str("sku"),
                    Weight = Dec(p, "weight"),
                    Dimensions = dims.ValueKind == JsonValueKind.Object
                        ? new Dimensions { Width = Dec(dims, "width"), Height = Dec(dims, "height"), Depth = Dec(dims, "depth") }
                        : new Dimensions(),
                    WarrantyInformation = Str("warrantyInformation"),
                    ShippingInformation = Str("shippingInformation"),
                    AvailabilityStatus = Str("availabilityStatus"),
                    Reviews = reviews,
                    ReturnPolicy = Str("returnPolicy"),
                    MinimumOrderQuantity = p.TryGetProperty("minimumOrderQuantity", out var moq) ? moq.GetInt32() : 0,
                    Meta = meta.ValueKind == JsonValueKind.Object
                        ? new MetaData
                        {
                            CreatedAt = Date(meta, "createdAt"),
                            UpdatedAt = Date(meta, "updatedAt"),
                            Barcode = meta.TryGetProperty("barcode", out var bc) ? bc.GetString() ?? string.Empty : string.Empty,
                            QrCode = meta.TryGetProperty("qrCode", out var qr) ? qr.GetString() ?? string.Empty : string.Empty
                        }
                        : new MetaData(),
                    Images = p.TryGetProperty("images", out var imgs) ? imgs.EnumerateArray().Select(i => i.GetString() ?? "").ToList() : new List<string>()
                });
            }

            return products;
        }
    }
}
