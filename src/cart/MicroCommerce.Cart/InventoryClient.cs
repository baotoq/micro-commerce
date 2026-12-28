using Grpc.Core;
using MicroCommerce.Carts.Domain;
using MicroCommerce.Contracts.Inventory.V1;

namespace MicroCommerce.Carts;

/// <summary>What a Cart needs of Inventory (041).</summary>
public interface IInventoryClient
{
    /// <summary>
    /// How many of each Product can still be bought, or null while Inventory can't say. That is no reason to hide the Cart:
    /// Inventory has the last word when the Order is placed.
    /// </summary>
    Task<IReadOnlyDictionary<ProductId, int>?> GetAvailabilityAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct);
}

public sealed partial class GrpcInventoryClient(
    InventoryService.InventoryServiceClient inventory, TimeProvider timeProvider, ILogger<GrpcInventoryClient> logger) : IInventoryClient
{
    // Shorter than for Catalog, because the Cart can be shown without it.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyDictionary<ProductId, int>?> GetAvailabilityAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return new Dictionary<ProductId, int>();

        var request = new GetAvailabilityRequest();
        request.ProductIds.AddRange(productIds.Select(id => id.Value.ToString()));
        try
        {
            var response = await inventory.GetAvailabilityAsync(request, deadline: timeProvider.GetUtcNow().UtcDateTime + Timeout, cancellationToken: ct);
            return response.Products.ToDictionary(p => ProductId.From(Guid.Parse(p.ProductId)), p => p.Availability);
        }
        catch (RpcException e) when (e.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            LogUnavailable(e);
            return null;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Inventory can't be reached, so a Cart is shown without what is available")]
    private partial void LogUnavailable(Exception exception);
}
