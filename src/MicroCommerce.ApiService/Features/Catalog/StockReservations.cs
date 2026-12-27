using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>
/// A line that couldn't be reserved. <see cref="Availability"/> is null when Buyers can't see the
/// Variant any more, and otherwise how many could still be bought.
/// </summary>
public sealed record ReservationShortfall(VariantId VariantId, int? Availability);

/// <summary>
/// The contract Catalog publishes for holding stock (Principle II, 008 plan R1). All operations
/// are idempotent.
/// </summary>
public interface IStockReservations
{
    /// <summary>
    /// Holds stock for every line until <paramref name="holdUntil"/>, or for none. Returns the lines that
    /// fell short; empty when everything is held.
    /// </summary>
    Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        CheckoutId checkoutId, IReadOnlyDictionary<VariantId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct);

    /// <summary>Frees whatever the Checkout still holds.</summary>
    Task ReleaseAsync(CheckoutId checkoutId, CancellationToken ct);

    /// <summary>
    /// The Checkout was Paid: lowers stock by what it holds and ends its Reservations. Released ones stay
    /// released, so a Checkout must be settled as either Paid or Expired before this or a release is called.
    /// </summary>
    Task ConsumeAsync(CheckoutId checkoutId, CancellationToken ct);
}

public sealed class StockReservations(CatalogDbContext db, TimeProvider timeProvider) : IStockReservations
{
    // Those who wait for a Variant's lock hold a connection. In a rush they would hold the whole pool, and
    // everyone else would wait with them. So only a few get that far, and the rest wait here without one.
    private const int MaxConcurrent = 16;
    private static readonly SemaphoreSlim Turns = new(MaxConcurrent);

    public async Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        CheckoutId checkoutId, IReadOnlyDictionary<VariantId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct)
    {
        await Turns.WaitAsync(ct);
        try
        {
            // Without the lock first: once everything is sold, latecomers don't have to queue for it.
            var shortfalls = await FindShortfallsAsync(quantities, ct);
            if (shortfalls.Count > 0 && !await db.Reservations.AnyAsync(r => r.CheckoutId == checkoutId, ct)) return shortfalls;

            // The strategy may run this again after a transient failure, even one after the commit.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(() => ReserveLockedAsync(checkoutId, quantities, holdUntil, ct));
        }
        finally
        {
            Turns.Release();
        }
    }

    private async Task<IReadOnlyList<ReservationShortfall>> ReserveLockedAsync(
        CheckoutId checkoutId, IReadOnlyDictionary<VariantId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Everything below is read once the locks are held, so it includes what the previous holder reserved.
        await db.LockVariantsAsync(quantities.Keys.ToList(), ct);
        if (await db.Reservations.AnyAsync(r => r.CheckoutId == checkoutId, ct)) return [];

        var shortfalls = await FindShortfallsAsync(quantities, ct);
        if (shortfalls.Count > 0) return shortfalls;

        db.Reservations.AddRange(quantities.Select(q => Reservation.Hold(checkoutId, q.Key, q.Value, holdUntil)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [];
    }

    private async Task<List<ReservationShortfall>> FindShortfallsAsync(IReadOnlyDictionary<VariantId, int> quantities, CancellationToken ct)
    {
        var variantIds = quantities.Keys.ToList();
        var stock = await db.Products.AsNoTracking().VisibleToBuyers()
            .SelectMany(p => p.Variants)
            .Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Stock, ct);
        var reserved = await db.ReservedAsync(variantIds, timeProvider.GetUtcNow(), ct);

        var shortfalls = new List<ReservationShortfall>();
        foreach (var (variantId, quantity) in quantities)
        {
            int? availability = stock.TryGetValue(variantId, out var units) ? Availability.Of(units, reserved.GetValueOrDefault(variantId)) : null;
            if (availability is null || availability < quantity) shortfalls.Add(new ReservationShortfall(variantId, availability));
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

    public async Task ConsumeAsync(CheckoutId checkoutId, CancellationToken ct)
    {
        var variantIds = await db.Reservations.AsNoTracking()
            .Where(r => r.CheckoutId == checkoutId && r.State == ReservationState.Reserved)
            .Select(r => r.VariantId)
            .ToListAsync(ct);
        if (variantIds.Count == 0) return;

        var products = await db.Products.AsNoTracking()
            .Where(p => p.Variants.Any(v => variantIds.Contains(v.Id)))
            .Select(p => new { p.Id, VariantIds = p.Variants.Where(v => variantIds.Contains(v.Id)).Select(v => v.Id).ToList() })
            .ToListAsync(ct);

        // One Product per transaction (Principle II). A repeat after a crash in between finds only what is left.
        var strategy = db.Database.CreateExecutionStrategy();
        foreach (var product in products)
            await strategy.ExecuteAsync(() => ConsumeLockedAsync(checkoutId, product.Id, product.VariantIds, ct));

        // Variants that their Merchant edited away: there is no stock to lower.
        var gone = variantIds.Except(products.SelectMany(p => p.VariantIds)).ToList();
        if (gone.Count > 0) await strategy.ExecuteAsync(() => ConsumeLockedAsync(checkoutId, null, gone, ct));
    }

    private async Task ConsumeLockedAsync(CheckoutId checkoutId, ProductId? productId, IReadOnlyCollection<VariantId> variantIds, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The Product first, as a Merchant's edit does: the two then wait for each other, and neither is lost.
        // The Variants next, so that whoever is reserving them sees either all of this or nothing.
        if (productId is { } id) await db.Database.ExecuteSqlAsync($"SELECT 1 FROM catalog.products WHERE id = {id.Value} FOR UPDATE", ct);
        await db.LockVariantsAsync(variantIds, ct);

        var product = productId is null ? null : await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct);
        var held = await db.Reservations
            .Where(r => r.CheckoutId == checkoutId && variantIds.Contains(r.VariantId))
            .ToListAsync(ct);
        foreach (var reservation in held)
        {
            if (reservation.Consume()) product?.DeductStock(reservation.VariantId, reservation.Quantity);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
