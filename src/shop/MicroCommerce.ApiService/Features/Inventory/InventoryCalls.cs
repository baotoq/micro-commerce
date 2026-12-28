using Grpc.Core;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Contracts.Inventory.V1;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Inventory;

/// <summary>What Checkout asks of Inventory (041 FR-007).</summary>
public sealed class InventoryCalls(IStockReservations reservations) : InventoryService.InventoryServiceBase
{
    public override async Task<ReserveResponse> Reserve(ReserveRequest request, ServerCallContext context)
    {
        if (request.HoldUntil is null) throw GrpcRequests.Invalid("hold_until is required.");
        if (request.Lines.Count == 0) throw GrpcRequests.Invalid("lines must name a Product.");
        var quantities = new Dictionary<ProductId, int>();
        foreach (var line in request.Lines)
        {
            if (line.Quantity <= 0) throw GrpcRequests.Invalid("lines.quantity must be above 0.");
            if (!quantities.TryAdd(ProductId.From(GrpcRequests.ReadId(line.ProductId, "lines.product_id")), line.Quantity))
            {
                throw GrpcRequests.Invalid("lines must name each Product once.");
            }
        }

        var shortfalls = await reservations.ReserveAsync(
            OrderOf(request.OrderId), quantities, request.HoldUntil.ToDateTimeOffset(), context.CancellationToken);
        var response = new ReserveResponse();
        response.Shortfalls.AddRange(shortfalls.Select(s => new Shortfall { ProductId = s.ProductId.Value.ToString(), Availability = s.Availability }));
        return response;
    }

    public override async Task<ReleaseResponse> Release(ReleaseRequest request, ServerCallContext context)
    {
        await reservations.ReleaseAsync(OrderOf(request.OrderId), context.CancellationToken);
        return new ReleaseResponse();
    }

    public override async Task<ConsumeResponse> Consume(ConsumeRequest request, ServerCallContext context)
    {
        await reservations.ConsumeAsync(OrderOf(request.OrderId), context.CancellationToken);
        return new ConsumeResponse();
    }

    private static OrderId OrderOf(string id) => OrderId.From(GrpcRequests.ReadId(id, "order_id"));
}
