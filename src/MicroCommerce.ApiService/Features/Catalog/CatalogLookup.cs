using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.FlashSales;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>A Variant that Buyers can see now, with what a Cart line needs.</summary>
public sealed record VariantOffer(
    VariantId VariantId,
    ProductId ProductId,
    string ProductName,
    IReadOnlyList<string> OptionValues,
    MerchantId MerchantId,
    string ShopName,
    Money UnitPrice,
    int Availability,
    FlashSaleTerms? FlashSale,
    string? CoverImageUrl);

/// <summary>
/// The contract Catalog publishes so that Buying reads Variants without touching Catalog data
/// (Principle II, 008 plan R1).
/// </summary>
public interface ICatalogLookup
{
    /// <summary>The offers to an Account by Variant, at the price it would pay now. One that Buyers can't see, or that no longer exists, is absent.</summary>
    Task<IReadOnlyDictionary<VariantId, VariantOffer>> GetOffersAsync(
        IReadOnlyCollection<VariantId> variantIds, AccountId accountId, CancellationToken ct);
}

public sealed class CatalogLookup(CatalogDbContext db, IMerchantDirectory merchants, TimeProvider timeProvider) : ICatalogLookup
{
    public async Task<IReadOnlyDictionary<VariantId, VariantOffer>> GetOffersAsync(
        IReadOnlyCollection<VariantId> variantIds, AccountId accountId, CancellationToken ct)
    {
        if (variantIds.Count == 0) return new Dictionary<VariantId, VariantOffer>();

        var rows = await db.Products.AsNoTracking().VisibleToBuyers()
            .SelectMany(p => p.Variants, (p, v) => new
            {
                p.Id,
                p.Name,
                p.MerchantId,
                VariantId = v.Id,
                v.OptionValues,
                v.Price,
                v.Stock,
                Cover = p.Images.Where(i => i.Position == 0).Select(i => (ProductImageId?)i.Id).FirstOrDefault()
            })
            .Where(x => variantIds.Contains(x.VariantId))
            .ToListAsync(ct);
        var prices = await db.CurrentPricesAsync(
            rows.Select(r => new ListedVariant(r.VariantId, r.Price, r.Stock)).ToList(), accountId, timeProvider.GetUtcNow(), ct);
        var shops = await merchants.GetShopsAsync(rows.Select(r => r.MerchantId).Distinct().ToList(), ct);

        return rows
            .Where(r => shops.ContainsKey(r.MerchantId))
            .ToDictionary(r => r.VariantId, r => new VariantOffer(
                r.VariantId, r.Id, r.Name, r.OptionValues, r.MerchantId, shops[r.MerchantId].ShopName,
                prices[r.VariantId].Price, prices[r.VariantId].Availability, prices[r.VariantId].FlashSale,
                r.Cover is { } cover ? MarketplaceUrls.Image(r.Id, cover) : null));
    }
}

internal static class ReservationQueries
{
    /// <summary>
    /// Locks the Variants until the transaction ends. In ID order, so those who share Variants queue
    /// instead of deadlocking.
    /// </summary>
    public static async Task LockVariantsAsync(this CatalogDbContext db, IReadOnlyCollection<VariantId> variantIds, CancellationToken ct)
    {
        var ids = variantIds.Select(id => id.Value).ToArray();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM catalog.variants WHERE id = ANY({ids}) ORDER BY id FOR UPDATE", ct);
    }

    public static Task<IReadOnlyDictionary<VariantId, int>> ReservedAsync(
        this CatalogDbContext db, Product product, DateTimeOffset now, CancellationToken ct) =>
        db.ReservedAsync(product.Variants.Select(v => v.Id).ToList(), now, ct);

    /// <summary>How many units active Reservations hold, by Variant. A Variant with none is absent.</summary>
    public static async Task<IReadOnlyDictionary<VariantId, int>> ReservedAsync(
        this CatalogDbContext db, IReadOnlyCollection<VariantId> variantIds, DateTimeOffset now, CancellationToken ct) =>
        await db.Reservations.AsNoTracking()
            .Where(Reservation.ActiveAt(now))
            .Where(r => variantIds.Contains(r.VariantId))
            .GroupBy(r => r.VariantId)
            .Select(g => new { VariantId = g.Key, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Quantity, ct);
}
