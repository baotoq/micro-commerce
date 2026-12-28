using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record DeliveryAddressDto(string RecipientName, string Phone, string Street, string Ward, string Province);

public sealed record OrderLineResponse(Guid ProductId, string ProductName, long UnitPrice, int Quantity);

public sealed record OrderResponse(
    Guid Id,
    string Status,
    DateTimeOffset PlacedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? PaidAt,
    DateTimeOffset? DeliveredAt,
    DeliveryAddressDto DeliveryAddress,
    long ItemsTotal,
    long ShippingFee,
    long Total,
    IReadOnlyList<OrderLineResponse> Lines)
{
    public static OrderResponse From(Order o) => new(
        o.Id.Value,
        o.Status.ToString(),
        o.PlacedAt,
        o.ExpiresAt,
        o.PaidAt,
        o.DeliveredAt,
        new DeliveryAddressDto(
            o.DeliveryAddress.RecipientName, o.DeliveryAddress.Phone, o.DeliveryAddress.Street, o.DeliveryAddress.Ward, o.DeliveryAddress.Province),
        o.ItemsTotal.Value,
        o.ShippingFee.Value,
        o.Total.Value,
        o.Lines.Select(l => new OrderLineResponse(l.ProductId.Value, l.ProductName, l.UnitPrice.Value, l.Quantity)).ToList());
}

/// <summary>A Cart line that stopped an Order from being placed.</summary>
public sealed record OrderLineProblem(Guid ProductId, CartLineReason Reason, int? Availability);
