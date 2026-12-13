using EcommerceMiddleware.Config;
using EcommerceMiddleware.Services.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcommerceMiddleware.Controllers.ProductsController
{
    /// <summary>
    /// Public catalog. Requests are served from the in-memory catalog that <see cref="CatalogRefreshService"/>
    /// rebuilds in the background; a request never calls a supplier.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class ProductsController : ControllerBase
    {
        // Only right after a restart, before the first supplier fetch has finished.
        private static readonly TimeSpan FirstLoadWait = TimeSpan.FromSeconds(10);

        private readonly CatalogStore _catalog;

        public ProductsController(CatalogStore catalog)
        {
            _catalog = catalog;
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> GetProductData(CancellationToken ct)
        {
            var snapshot = await _catalog.GetAsync(FirstLoadWait, ct);
            if (snapshot == null) return CatalogUnavailable();

            Response.Headers.CacheControl = "public, max-age=60";
            return File(snapshot.ListJson, "application/json");
        }

        [AllowAnonymous]
        [HttpGet("{id}")]
        public async Task<IActionResult> GetProductById(int id, [FromQuery] string vendor, CancellationToken ct)
        {
            var snapshot = await _catalog.GetAsync(FirstLoadWait, ct);
            if (snapshot == null) return CatalogUnavailable();

            if (!snapshot.ProductJsonByKey.TryGetValue(CatalogSnapshot.Key(vendor, id.ToString()), out var json))
            {
                return NotFound(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, "Product not found.", null, null, false));
            }

            Response.Headers.CacheControl = "public, max-age=60";
            return File(json, "application/json");
        }

        private ObjectResult CatalogUnavailable()
        {
            Response.Headers.RetryAfter = "10";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_FAIL, "The catalog is loading. Please try again shortly.", null, null, false));
        }
    }
}
