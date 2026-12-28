using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.Storefront;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>A Product that Buyers can see now, with what a Cart line needs.</summary>
public sealed record ProductOffer(ProductId ProductId, string ProductName, Money UnitPrice, int Availability, string? CoverImageUrl);

/// <summary>The contract Catalog publishes so that Buying reads Products without touching Catalog data (Principle II).</summary>
public interface ICatalogLookup
{
    /// <summary>The offers by Product. One that Buyers can't see, or that doesn't exist, is absent.</summary>
    Task<IReadOnlyDictionary<ProductId, ProductOffer>> GetOffersAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct);
}

public sealed class CatalogLookup(CatalogDbContext db, TimeProvider timeProvider) : ICatalogLookup
{
    public async Task<IReadOnlyDictionary<ProductId, ProductOffer>> GetOffersAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return new Dictionary<ProductId, ProductOffer>();

        var rows = await db.Products.AsNoTracking().VisibleToBuyers()
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.Price,
                p.Stock,
                Cover = p.Images.Where(i => i.Position == 0).Select(i => (ProductImageId?)i.Id).FirstOrDefault()
            })
            .ToListAsync(ct);
        var reserved = await db.ReservedAsync(rows.Select(r => r.Id).ToList(), timeProvider.GetUtcNow(), ct);

        return rows.ToDictionary(r => r.Id, r => new ProductOffer(
            r.Id, r.Name, r.Price, Availability.Of(r.Stock, reserved.GetValueOrDefault(r.Id)),
            r.Cover is { } cover ? StorefrontUrls.Image(r.Id, cover) : null));
    }
}

internal static class ReservationQueries
{
    /// <summary>
    /// Locks the Products until the transaction ends. In ID order, so those who share Products queue
    /// instead of deadlocking.
    /// </summary>
    public static async Task LockProductsAsync(this CatalogDbContext db, IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        var ids = productIds.Select(id => id.Value).ToArray();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM catalog.products WHERE id = ANY({ids}) ORDER BY id FOR UPDATE", ct);
    }

    /// <summary>How many units of one Product active Reservations hold.</summary>
    public static Task<int> ReservedAsync(this CatalogDbContext db, ProductId productId, DateTimeOffset now, CancellationToken ct) =>
        db.Reservations.AsNoTracking().Where(Reservation.ActiveAt(now)).Where(r => r.ProductId == productId).SumAsync(r => r.Quantity, ct);

    /// <summary>How many units active Reservations hold, by Product. A Product with none is absent.</summary>
    public static async Task<IReadOnlyDictionary<ProductId, int>> ReservedAsync(
        this CatalogDbContext db, IReadOnlyCollection<ProductId> productIds, DateTimeOffset now, CancellationToken ct) =>
        await db.Reservations.AsNoTracking()
            .Where(Reservation.ActiveAt(now))
            .Where(r => productIds.Contains(r.ProductId))
            .GroupBy(r => r.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Quantity, ct);
}
