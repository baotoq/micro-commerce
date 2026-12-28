using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.MerchantProducts;

/// <summary>
/// The signed-in Merchant's own Products. Every Merchant Centre read and write goes through
/// <see cref="Products"/>, never <c>db.Products</c>, so another Merchant's Product is simply not
/// found (FR-016).
/// </summary>
public sealed class MerchantCatalog(CatalogDbContext db, ICurrentMerchant currentMerchant, TimeProvider timeProvider)
{
    public CatalogDbContext Db => db;

    public IQueryable<Product> Products => db.Products.Where(p => p.MerchantId == currentMerchant.Id);

    /// <summary>The Product as its Merchant sees it, with what active Reservations hold.</summary>
    public async Task<MerchantProductResponse> ToResponseAsync(Product product, CancellationToken ct) =>
        MerchantProductResponse.From(product, await db.ReservedAsync(product, timeProvider.GetUtcNow(), ct));
}
