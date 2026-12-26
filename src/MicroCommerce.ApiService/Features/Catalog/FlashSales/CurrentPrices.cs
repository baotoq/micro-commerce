using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.FlashSales;

/// <summary>A Variant's own price and stock, as its Merchant set them.</summary>
public readonly record struct ListedVariant(VariantId Id, Money Price, int Stock);

/// <summary>
/// The one place that turns a Variant's own price and stock into what Buyers pay and can buy now, so
/// lists, Product pages, Carts and Checkouts always agree (022 FR-010).
/// </summary>
internal static class CurrentPrices
{
    /// <param name="accountId">Whose Flash Sale limit applies; null for a visitor.</param>
    public static async Task<IReadOnlyDictionary<VariantId, CurrentPrice>> CurrentPricesAsync(
        this CatalogDbContext db, IReadOnlyCollection<ListedVariant> variants, AccountId? accountId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = variants.Select(v => v.Id).ToList();
        var reserved = await db.ReservedAsync(ids, now, ct);
        var offers = await db.RunningOffersAsync(ids, accountId, now, ct);
        return variants.ToDictionary(v => v.Id, v => CurrentPrice.Of(
            v.Price, Availability.Of(v.Stock, reserved.GetValueOrDefault(v.Id)), offers.GetValueOrDefault(v.Id)));
    }

    /// <summary>The offers running now, by Variant. At most one each: Flash Sales of a Variant never overlap.</summary>
    public static async Task<IReadOnlyDictionary<VariantId, RunningOffer>> RunningOffersAsync(
        this CatalogDbContext db, IReadOnlyCollection<VariantId> variantIds, AccountId? accountId, DateTimeOffset now, CancellationToken ct)
    {
        var active = db.Reservations.Where(Reservation.ActiveAt(now));
        var offers = await db.FlashSales.AsNoTracking()
            .Where(FlashSale.RunningAt(now))
            .SelectMany(s => s.Offers, (s, o) => new { s.Id, s.EndsAt, s.LimitPerAccount, o.VariantId, o.Price, o.Units })
            .Where(o => variantIds.Contains(o.VariantId))
            .Select(o => new
            {
                Offer = o,
                Sold = active.Where(r => r.VariantId == o.VariantId && r.FlashSaleId == o.Id).Sum(r => r.Quantity),
                SoldToAccount = active.Where(r => r.VariantId == o.VariantId && r.FlashSaleId == o.Id && r.AccountId == accountId).Sum(r => r.Quantity),
            })
            .ToListAsync(ct);
        return offers.ToDictionary(x => x.Offer.VariantId, x => new RunningOffer(
            x.Offer.Id, x.Offer.Price, x.Offer.Units, x.Sold, x.Offer.EndsAt, x.Offer.LimitPerAccount, x.SoldToAccount));
    }
}
