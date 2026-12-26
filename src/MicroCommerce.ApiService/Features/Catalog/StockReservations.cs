using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.FlashSales;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>
/// A line that couldn't be reserved. <see cref="Availability"/> is null when Buyers can't see the
/// Variant any more, and otherwise how many could still be bought. <see cref="FlashSale"/> means that
/// the Flash Sale it was priced by has too few left for this Account, or is over.
/// </summary>
public sealed record ReservationShortfall(VariantId VariantId, int? Availability, bool FlashSale = false);

/// <summary>Units wanted, and the Flash Sale whose price they were offered at, if any.</summary>
public readonly record struct ReservationLine(int Quantity, FlashSaleId? FlashSaleId = null);

/// <summary>
/// The contract Catalog publishes for holding stock (Principle II, 008 plan R1). Both operations
/// are idempotent.
/// </summary>
public interface IStockReservations
{
    /// <summary>
    /// Holds stock for every line until <paramref name="holdUntil"/>, or for none. Returns the lines that
    /// fell short; empty when everything is held.
    /// </summary>
    Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        CheckoutId checkoutId, AccountId accountId, IReadOnlyDictionary<VariantId, ReservationLine> lines, DateTimeOffset holdUntil, CancellationToken ct);

    /// <summary>Frees whatever the Checkout still holds.</summary>
    Task ReleaseAsync(CheckoutId checkoutId, CancellationToken ct);
}

public sealed class StockReservations(CatalogDbContext db, TimeProvider timeProvider) : IStockReservations
{
    // Those who wait for a Variant's lock hold a connection. In a rush they would hold the whole pool, and
    // everyone else would wait with them. So only a few get that far, and the rest wait here without one.
    private const int MaxConcurrent = 16;
    private static readonly SemaphoreSlim Turns = new(MaxConcurrent);

    public async Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        CheckoutId checkoutId, AccountId accountId, IReadOnlyDictionary<VariantId, ReservationLine> lines, DateTimeOffset holdUntil, CancellationToken ct)
    {
        await Turns.WaitAsync(ct);
        try
        {
            // Without the lock first: once everything is sold, latecomers don't have to queue for it.
            var shortfalls = await FindShortfallsAsync(accountId, lines, ct);
            if (shortfalls.Count > 0 && !await db.Reservations.AnyAsync(r => r.CheckoutId == checkoutId, ct)) return shortfalls;

            // The strategy may run this again after a transient failure, even one after the commit.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(() => ReserveLockedAsync(checkoutId, accountId, lines, holdUntil, ct));
        }
        finally
        {
            Turns.Release();
        }
    }

    private async Task<IReadOnlyList<ReservationShortfall>> ReserveLockedAsync(
        CheckoutId checkoutId, AccountId accountId, IReadOnlyDictionary<VariantId, ReservationLine> lines, DateTimeOffset holdUntil, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Everything below is read once the locks are held, so it includes what the previous holder reserved.
        await db.LockVariantsAsync(lines.Keys.ToList(), ct);
        if (await db.Reservations.AnyAsync(r => r.CheckoutId == checkoutId, ct)) return [];

        var shortfalls = await FindShortfallsAsync(accountId, lines, ct);
        if (shortfalls.Count > 0) return shortfalls;

        db.Reservations.AddRange(lines.Select(l =>
            Reservation.Hold(checkoutId, accountId, l.Key, l.Value.Quantity, l.Value.FlashSaleId, holdUntil)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [];
    }

    private async Task<List<ReservationShortfall>> FindShortfallsAsync(
        AccountId accountId, IReadOnlyDictionary<VariantId, ReservationLine> lines, CancellationToken ct)
    {
        var variantIds = lines.Keys.ToList();
        var listed = await db.Products.AsNoTracking().VisibleToBuyers()
            .SelectMany(p => p.Variants)
            .Where(v => variantIds.Contains(v.Id))
            .Select(v => new ListedVariant(v.Id, v.Price, v.Stock))
            .ToListAsync(ct);
        var offers = await db.CurrentPricesAsync(listed, accountId, timeProvider.GetUtcNow(), ct);

        var shortfalls = new List<ReservationShortfall>();
        foreach (var (variantId, line) in lines)
        {
            var offer = offers.GetValueOrDefault(variantId);
            if (offer is null || offer.Availability < line.Quantity)
                shortfalls.Add(new ReservationShortfall(variantId, offer?.Availability));
            else if (line.FlashSaleId is { } saleId && (offer.FlashSale?.FlashSaleId != saleId || offer.FlashSale.CanBuy < line.Quantity))
                shortfalls.Add(new ReservationShortfall(variantId, offer.FlashSale?.CanBuy ?? 0, FlashSale: true));
        }

        return shortfalls;
    }

    public async Task ReleaseAsync(CheckoutId checkoutId, CancellationToken ct)
    {
        var held = await db.Reservations
            .Where(r => r.CheckoutId == checkoutId && r.State == ReservationState.Reserved)
            .ToListAsync(ct);
        foreach (var reservation in held) reservation.Release();
        await db.SaveChangesAsync(ct);
    }
}
