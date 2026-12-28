using MicroCommerce.Inventory.Data;
using MicroCommerce.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.Inventory;

/// <summary>A line that couldn't be reserved, and how many could still be bought.</summary>
public sealed record ReservationShortfall(ProductId ProductId, int Availability);

/// <summary>Holds stock for Orders. All operations are idempotent.</summary>
public sealed class StockReservations(InventoryDbContext db, TimeProvider timeProvider)
{
    // Those who wait for a Product's lock hold a connection. In a rush they would hold the whole pool, and
    // everyone else would wait with them. So only a few get that far, and the rest wait here without one.
    private const int MaxConcurrent = 16;
    private static readonly SemaphoreSlim Turns = new(MaxConcurrent);

    /// <summary>
    /// Holds stock for every line until <paramref name="holdUntil"/>, or for none. Returns the lines that
    /// fell short; empty when everything is held.
    /// </summary>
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
        await db.LockStockAsync(quantities.Keys.ToList(), ct);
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
        var levels = await db.LevelsAsync(quantities.Keys.ToList(), timeProvider.GetUtcNow(), ct);
        return quantities
            .Where(q => levels[q.Key].Availability < q.Value)
            .Select(q => new ReservationShortfall(q.Key, levels[q.Key].Availability))
            .ToList();
    }

    /// <summary>
    /// Moves the deadline of whatever the Order still holds to <paramref name="holdUntil"/>, unless it is later already. One
    /// statement, so that it can't undo a release or a sale at the same moment.
    /// </summary>
    public Task KeepAsync(OrderId orderId, DateTimeOffset holdUntil, CancellationToken ct) => db.Reservations
        .Where(r => r.OrderId == orderId && r.State == ReservationState.Reserved && r.HoldUntil < holdUntil)
        .ExecuteUpdateAsync(set => set.SetProperty(r => r.HoldUntil, holdUntil), ct);

    /// <summary>Frees whatever the Order still holds.</summary>
    public async Task ReleaseAsync(OrderId orderId, CancellationToken ct)
    {
        var held = await db.Reservations
            .Where(r => r.OrderId == orderId && r.State == ReservationState.Reserved)
            .ToListAsync(ct);
        foreach (var reservation in held) reservation.Release();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The Order was Paid: lowers stock by what it holds and ends its Reservations. Released ones stay
    /// released, so an Order must be settled as either Paid or Cancelled before this or a release is called.
    /// </summary>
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
        await db.LockStockAsync([productId], ct);

        var item = await db.StockItems.SingleAsync(s => s.Id == productId, ct);
        var reservation = await db.Reservations.SingleAsync(r => r.OrderId == orderId && r.ProductId == productId, ct);
        if (reservation.Consume()) item.Deduct(reservation.Quantity);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
