using System.Collections.Concurrent;
using MicroCommerce.Carts.Domain;

namespace MicroCommerce.Carts.Tests;

/// <summary>Stands in for Inventory. Its own tests check how it counts.</summary>
public sealed class FakeInventory : IInventoryClient
{
    private readonly ConcurrentDictionary<ProductId, int> _available = new();
    private readonly ConcurrentDictionary<ProductId, bool> _unanswered = new();

    public void Set(Guid id, int availability) => _available[ProductId.From(id)] = availability;

    /// <summary>Asking for this Product goes as if Inventory were away. Other tests run at the same time, so it can't be away for all.</summary>
    public void GoAwayFor(Guid id) => _unanswered[ProductId.From(id)] = true;

    public Task<IReadOnlyDictionary<ProductId, int>?> GetAvailabilityAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<ProductId, int>?>(productIds.Any(_unanswered.ContainsKey)
            ? null
            : productIds.ToDictionary(id => id, id => _available.GetValueOrDefault(id)));
}
