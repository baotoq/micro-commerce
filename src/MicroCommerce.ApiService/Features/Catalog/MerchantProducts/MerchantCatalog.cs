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

    /// <summary>
    /// Whether a changed price is no longer above the price of a Flash Sale that hasn't ended (022 edge
    /// case). A Flash Sale scheduled at the same moment can slip past; its price then never applies.
    /// </summary>
    public async Task<bool> UndercutsFlashSaleAsync(Product product, IReadOnlyDictionary<VariantId, Money> previous, CancellationToken ct)
    {
        var changed = product.Variants.Where(v => previous.TryGetValue(v.Id, out var price) && price != v.Price).ToDictionary(v => v.Id, v => v.Price);
        if (changed.Count == 0) return false;

        var ids = changed.Keys.ToList();
        var now = timeProvider.GetUtcNow();
        var offers = await db.FlashSales.AsNoTracking().Where(s => s.EndsAt > now).SelectMany(s => s.Offers)
            .Where(o => ids.Contains(o.VariantId)).Select(o => new { o.VariantId, o.Price }).ToListAsync(ct);
        return offers.Any(o => changed[o.VariantId].Value <= o.Price.Value);
    }

    /// <summary>The Product as its Merchant sees it, with what active Reservations hold.</summary>
    public async Task<MerchantProductResponse> ToResponseAsync(Product product, CancellationToken ct) =>
        MerchantProductResponse.From(product, await db.ReservedAsync(product, timeProvider.GetUtcNow(), ct));
}
