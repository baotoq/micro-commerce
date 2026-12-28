using MicroCommerce.ApiService.Features.Inventory.Data;
using MicroCommerce.Domain.Inventory;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Inventory;

/// <summary>What there is of a Product now, and what active Reservations hold of it. Version 0: nobody counted it yet.</summary>
public sealed record StockLevel(ProductId ProductId, int Stock, int Reserved, int Version)
{
    public int Availability => Domain.Inventory.Availability.Of(Stock, Reserved);
}

/// <summary>The contract Inventory publishes for reading Availability (Principle II).</summary>
public interface IStockLevels
{
    /// <summary>One level for every Product asked for, also for those that nobody counted yet.</summary>
    Task<IReadOnlyDictionary<ProductId, StockLevel>> GetAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct);
}

public sealed class StockLevels(InventoryDbContext db, TimeProvider timeProvider) : IStockLevels
{
    public Task<IReadOnlyDictionary<ProductId, StockLevel>> GetAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct) =>
        db.LevelsAsync(productIds, timeProvider.GetUtcNow(), ct);
}

internal static class StockQueries
{
    /// <summary>
    /// Locks the Products' stock until the transaction ends. In ID order, so those who share Products queue
    /// instead of deadlocking.
    /// </summary>
    public static async Task LockStockAsync(this InventoryDbContext db, IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        var ids = productIds.Select(id => id.Value).ToArray();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM inventory.stock_items WHERE product_id = ANY({ids}) ORDER BY product_id FOR UPDATE", ct);
    }

    public static async Task<IReadOnlyDictionary<ProductId, StockLevel>> LevelsAsync(
        this InventoryDbContext db, IReadOnlyCollection<ProductId> productIds, DateTimeOffset now, CancellationToken ct)
    {
        if (productIds.Count == 0) return new Dictionary<ProductId, StockLevel>();

        var items = await db.StockItems.AsNoTracking()
            .Where(s => productIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        var reserved = await db.Reservations.AsNoTracking()
            .Where(Reservation.ActiveAt(now))
            .Where(r => productIds.Contains(r.ProductId))
            .GroupBy(r => r.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Quantity, ct);

        return productIds.Distinct().ToDictionary(id => id, id =>
        {
            var item = items.GetValueOrDefault(id);
            return new StockLevel(id, item?.Stock ?? 0, reserved.GetValueOrDefault(id), item?.Version ?? 0);
        });
    }
}
