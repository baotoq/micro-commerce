using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>The response to send instead of changing the Product.</summary>
public sealed record RefusedChange(IResult Response);

/// <summary>A Product that may change now, or why not.</summary>
public union ProductForChange(Product, RefusedChange);

/// <summary>The Catalog as an Admin works on it.</summary>
public sealed class AdminCatalog(CatalogDbContext db, TimeProvider timeProvider)
{
    public CatalogDbContext Db => db;

    /// <summary>The Product as an Admin sees it, with what active Reservations hold.</summary>
    public async Task<AdminProductResponse> ToResponseAsync(Product product, CancellationToken ct) =>
        AdminProductResponse.From(product, await db.ReservedAsync(product.Id, timeProvider.GetUtcNow(), ct));

    /// <summary>
    /// Loads a Product for a change, or the response that refuses it: 404 when there is none, and 409
    /// product-version-conflict when <paramref name="version"/> is stale.
    /// </summary>
    public async Task<ProductForChange> LoadForChangeAsync(Guid id, int? version, CancellationToken ct)
    {
        var productId = ProductId.From(id);
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null) return new RefusedChange(TypedResults.NotFound());
        if (version is not null && product.Version != version) return new RefusedChange(Problems.Conflict(Problems.ProductVersionConflict));
        return product;
    }
}
