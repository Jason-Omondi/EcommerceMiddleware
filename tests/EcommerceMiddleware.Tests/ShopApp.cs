using System.Net;
using System.Text;
using EcommerceMiddleware.Services.Catalog;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceMiddleware.Tests;

/// <summary>
/// Fake suppliers: count every call, answer after a delay, and can be switched to fail.
/// </summary>
public sealed class FakeSuppliers : HttpMessageHandler
{
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public bool Failing { get; set; }
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(300);

    private const string FakeStore = """
        [{"id":1,"title":"Backpack","price":10.0,"description":"d","category":"bags","image":"https://img/1.png","rating":{"rate":4.5,"count":10}},
         {"id":2,"title":"T-shirt","price":5.0,"description":"d","category":"clothes","image":"https://img/2.png","rating":{"rate":4.1,"count":3}}]
        """;
    private const string DummyJson = """
        {"products":[{"id":7,"title":"Phone","price":100,"category":"phones","thumbnail":"https://img/7.png","rating":4.2,
          "reviews":[{"rating":5,"comment":"ok","date":"2024-05-23T08:56:21.618Z","reviewerName":"A","reviewerEmail":"a@example.com"}]}]}
        """;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(Delay, ct);
        if (Failing) return new HttpResponseMessage(HttpStatusCode.BadGateway);
        var body = request.RequestUri!.AbsolutePath.Contains("fakestore") ? FakeStore : DummyJson;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public class ShopApp : WebApplicationFactory<Program>
{
    public FakeSuppliers Suppliers { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // Generated per run: no credentials (even fake ones) live in the source.
        builder.UseSetting("JwtSettings:SecretKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        builder.UseSetting("JwtSettings:Issuer", "EcommerceMiddleware");
        builder.UseSetting("JwtSettings:Audience", "EcommerceUsers");
        builder.UseSetting("ExternalApis:FakeStoreApiUrl", "http://suppliers.test/fakestore/products");
        builder.UseSetting("ExternalApis:DummyJsonApiUrl", "http://suppliers.test/dummyjson/products");
        builder.UseSetting("Catalog:RefreshMinutes", "600"); // tests trigger refreshes themselves
        builder.UseSetting("SecretsPath", Path.Combine(Path.GetTempPath(), "shop-tests-no-secrets"));

        // CI points this at a PostgreSQL service container to exercise the real database path.
        var pg = Environment.GetEnvironmentVariable("SHOP_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(pg))
            builder.UseSetting("ConnectionStrings:DefaultConnection", pg);

        builder.ConfigureTestServices(services =>
            services.AddHttpClient(VendorCatalogClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => Suppliers));
    }
}
