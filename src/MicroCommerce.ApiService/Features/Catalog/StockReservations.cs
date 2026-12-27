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
        CheckoutId checkoutId, IReadOnlyDictionary<VariantId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct);

    /// <summary>Frees whatever the Checkout still holds.</summary>
    Task ReleaseAsync(CheckoutId checkoutId, CancellationToken ct);
}

public sealed class StockReservations(CatalogDbContext db, TimeProvider timeProvider) : IStockReservations
{
    public Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(
        CheckoutId checkoutId, IReadOnlyDictionary<VariantId, int> quantities, DateTimeOffset holdUntil, CancellationToken ct)
    {
        var variantIds = quantities.Keys.ToList();
        var rawIds = variantIds.Select(id => id.Value).ToArray();

        // The strategy may run this again after a transient failure, even one after the commit.
        return db.Database.CreateExecutionStrategy().ExecuteAsync<IReadOnlyList<ReservationShortfall>>(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            // In ID order, so Checkouts that share Variants queue instead of deadlocking. Availability is
            // read only once the locks are held, so it includes what the previous holder reserved.
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM catalog.variants WHERE id = ANY({rawIds}) ORDER BY id FOR UPDATE", ct);

            if (await db.Reservations.AnyAsync(r => r.CheckoutId == checkoutId, ct)) return [];

            var stock = await db.Products.AsNoTracking().VisibleToBuyers()
                .SelectMany(p => p.Variants)
                .Where(v => variantIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Stock })
                .ToDictionaryAsync(v => v.Id, v => v.Stock, ct);
            var reserved = await db.ReservedAsync(variantIds, timeProvider.GetUtcNow(), ct);

            var shortfalls = new List<ReservationShortfall>();
            foreach (var (variantId, quantity) in quantities)
            {
                int? available = stock.TryGetValue(variantId, out var onHand)
                    ? Availability.Of(onHand, reserved.GetValueOrDefault(variantId))
                    : null;
                if (available is null || available < quantity) shortfalls.Add(new ReservationShortfall(variantId, available));
                else db.Reservations.Add(Reservation.Hold(checkoutId, variantId, quantity, holdUntil));
            }

            if (shortfalls.Count > 0)
            {
                db.ChangeTracker.Clear();
                return shortfalls;
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return [];
        });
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
