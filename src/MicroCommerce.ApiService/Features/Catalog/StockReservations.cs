using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.Storefront;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>
/// A line that couldn't be reserved. <see cref="Availability"/> is null when Buyers can't see the
/// Product any more, and otherwise how many could still be bought.
/// </summary>
public sealed record ReservationShortfall(ProductId ProductId, int? Availability);

/// <summary>
/// The contract Catalog publishes for holding stock (Principle II). All operations
/// are idempotent.
/// </summary>
public interface IStockReservations
{
    /// <summary>
    /// Holds stock for every line until <paramref name="holdUntil"/>, or for none. Returns the lines that
    /// fell short; empty when everything is held.
    /// </summary>
    Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        OrderId orderId, IReadOnlyDictionary<ProductId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct);

    /// <summary>Frees whatever the Order still holds.</summary>
    Task ReleaseAsync(OrderId orderId, CancellationToken ct);

    /// <summary>
    /// The Order was Paid: lowers stock by what it holds and ends its Reservations. Released ones stay
    /// released, so an Order must be settled as either Paid or Cancelled before this or a release is called.
    /// </summary>
    Task ConsumeAsync(OrderId orderId, CancellationToken ct);
}

public sealed class StockReservations(CatalogDbContext db, TimeProvider timeProvider) : IStockReservations
{
    // Those who wait for a Product's lock hold a connection. In a rush they would hold the whole pool, and
    // everyone else would wait with them. So only a few get that far, and the rest wait here without one.
    private const int MaxConcurrent = 16;
    private static readonly SemaphoreSlim Turns = new(MaxConcurrent);

    public async Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        OrderId orderId, IReadOnlyDictionary<ProductId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct)
    {
        await Turns.WaitAsync(ct);
        try
        {
            // Without the lock first: once everything is sold, latecomers don't have to queue for it.
            var shortfalls = await FindShortfallsAsync(quantities, ct);
            if (shortfalls.Count > 0 && !await db.Reservations.AnyAsync(r => r.OrderId == orderId, ct)) return shortfalls;

            // The strategy may run this again after a transient failure, even one after the commit.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(() => ReserveLockedAsync(orderId, quantities, holdUntil, ct));
        }
        finally
        {
            Turns.Release();
        }
    }

    private async Task<IReadOnlyList<ReservationShortfall>> ReserveLockedAsync(
        OrderId orderId, IReadOnlyDictionary<ProductId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Everything below is read once the locks are held, so it includes what the previous holder reserved.
        await db.LockProductsAsync(quantities.Keys.ToList(), ct);
        if (await db.Reservations.AnyAsync(r => r.OrderId == orderId, ct)) return [];

        var shortfalls = await FindShortfallsAsync(quantities, ct);
        if (shortfalls.Count > 0) return shortfalls;

        db.Reservations.AddRange(quantities.Select(q => Reservation.Hold(orderId, q.Key, q.Value, holdUntil)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [];
    }

    private async Task<List<ReservationShortfall>> FindShortfallsAsync(IReadOnlyDictionary<ProductId, int> quantities, CancellationToken ct)
    {
        var productIds = quantities.Keys.ToList();
        var stock = await db.Products.AsNoTracking().VisibleToBuyers()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Stock, ct);
        var reserved = await db.ReservedAsync(productIds, timeProvider.GetUtcNow(), ct);

        var shortfalls = new List<ReservationShortfall>();
        foreach (var (productId, quantity) in quantities)
        {
            int? availability = stock.TryGetValue(productId, out var units) ? Availability.Of(units, reserved.GetValueOrDefault(productId)) : null;
            if (availability is null || availability < quantity) shortfalls.Add(new ReservationShortfall(productId, availability));
        }

        return shortfalls;
    }

    public async Task ReleaseAsync(OrderId orderId, CancellationToken ct)
    {
        var held = await db.Reservations
            .Where(r => r.OrderId == orderId && r.State == ReservationState.Reserved)
            .ToListAsync(ct);
        foreach (var reservation in held) reservation.Release();
        await db.SaveChangesAsync(ct);
    }

    public async Task ConsumeAsync(OrderId orderId, CancellationToken ct)
    {
        var productIds = await db.Reservations.AsNoTracking()
            .Where(r => r.OrderId == orderId && r.State == ReservationState.Reserved)
            .Select(r => r.ProductId)
            .ToListAsync(ct);

        // One Product per transaction (Principle II). A repeat after a crash in between finds only what is left.
        var strategy = db.Database.CreateExecutionStrategy();
        foreach (var productId in productIds) await strategy.ExecuteAsync(() => ConsumeLockedAsync(orderId, productId, ct));
    }

    private async Task ConsumeLockedAsync(OrderId orderId, ProductId productId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // An Admin's edit and whoever is reserving the Product wait for this, and see either all of it or nothing.
        await db.LockProductsAsync([productId], ct);

        var product = await db.Products.SingleAsync(p => p.Id == productId, ct);
        var reservation = await db.Reservations.SingleAsync(r => r.OrderId == orderId && r.ProductId == productId, ct);
        if (reservation.Consume()) product.DeductStock(reservation.Quantity);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
