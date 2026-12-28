using Grpc.Core;
using MicroCommerce.ServiceDefaults.Calls;
using MicroCommerce.Contracts.Inventory.V1;
using MicroCommerce.Inventory.Domain;

namespace MicroCommerce.Inventory;

/// <summary>What Checkout and Cart ask of Inventory (041).</summary>
public sealed class InventoryCalls(StockReservations reservations, StockLevels levels) : InventoryService.InventoryServiceBase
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

    public override async Task<KeepResponse> Keep(KeepRequest request, ServerCallContext context)
    {
        if (request.HoldUntil is null) throw GrpcRequests.Invalid("hold_until is required.");
        await reservations.KeepAsync(OrderOf(request.OrderId), request.HoldUntil.ToDateTimeOffset(), context.CancellationToken);
        return new KeepResponse();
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

    public override async Task<GetAvailabilityResponse> GetAvailability(GetAvailabilityRequest request, ServerCallContext context)
    {
        if (request.ProductIds.Count > ProductsValidator.MaxProducts) throw GrpcRequests.Invalid($"product_ids can name {ProductsValidator.MaxProducts} Products at most.");
        var productIds = request.ProductIds.Select(id => ProductId.From(GrpcRequests.ReadId(id, "product_ids"))).ToList();
        var found = await levels.GetAsync(productIds, context.CancellationToken);
        var response = new GetAvailabilityResponse();
        response.Products.AddRange(found.Values.Select(l => new ProductAvailability { ProductId = l.ProductId.Value.ToString(), Availability = l.Availability }));
        return response;
    }

    private static OrderId OrderOf(string id) => OrderId.From(GrpcRequests.ReadId(id, "order_id"));
}
