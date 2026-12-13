using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EcommerceMiddleware.Services.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace EcommerceMiddleware.Tests;

public class CatalogTests(ShopApp app) : IClassFixture<ShopApp>
{
    // Regression for the load-test finding: 100 visitors on an empty cache made 200 supplier calls.
    [Fact]
    public async Task Hundred_simultaneous_visitors_cause_one_call_per_supplier()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        var before = app.Suppliers.Calls; // the startup refresh may already have run

        var responses = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => client.GetAsync("/api/Products", ct)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.True(app.Suppliers.Calls - before <= 2, $"expected at most 2 supplier calls, got {app.Suppliers.Calls - before}");

        var body = await responses[0].Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(3, body.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task A_single_product_is_found_by_vendor_and_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();

        var found = await client.GetAsync("/api/Products/7?vendor=DummyJson", ct);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var product = (await found.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("data");
        Assert.Equal("Phone", product.GetProperty("name").GetString());
        Assert.Equal(14000m, product.GetProperty("price").GetDecimal()); // 100 USD x 140

        // Reviewer emails from suppliers are personal data and must not be passed on.
        Assert.Equal("", product.GetProperty("reviews")[0].GetProperty("reviewerEmail").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/Products/999?vendor=DummyJson", ct)).StatusCode);
    }

    [Fact]
    public async Task When_suppliers_fail_the_last_good_catalog_is_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/Products", ct)).StatusCode); // loaded

        app.Suppliers.Failing = true;
        try
        {
            await app.Services.GetRequiredService<CatalogUpdater>().RefreshAsync(ct);

            var response = await client.GetAsync("/api/Products", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(3, body.GetProperty("data").GetArrayLength());
        }
        finally
        {
            app.Suppliers.Failing = false;
        }
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();
        await client.GetAsync("/api/Products", ct); // make sure the catalog has loaded
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", ct)).StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_require_a_token()
    {
        var response = await app.CreateClient().PostAsJsonAsync("/api/DataTransfer/change-password",
            new { currentPassword = "x", newPassword = "y" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
