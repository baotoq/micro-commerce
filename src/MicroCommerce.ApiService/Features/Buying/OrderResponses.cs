using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record DeliveryAddressDto(string RecipientName, string Phone, string Street, string Ward, string Province);

public sealed record OrderLineResponse(Guid ProductId, string ProductName, long UnitPrice, int Quantity);

/// <summary>One try at paying. The provider's own data stays with the provider.</summary>
public sealed record PaymentAttemptResponse(Guid Id, string Status, DateTimeOffset StartedAt);

public sealed record RefundResponse(Guid Id, long Amount, string Cause, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);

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
    IReadOnlyList<OrderLineResponse> Lines,
    IReadOnlyList<PaymentAttemptResponse> Attempts,
    IReadOnlyList<RefundResponse> Refunds)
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
        o.Lines.Select(l => new OrderLineResponse(l.ProductId.Value, l.ProductName, l.UnitPrice.Value, l.Quantity)).ToList(),
        o.Attempts.Select(a => new PaymentAttemptResponse(a.Id.Value, a.Status.ToString(), a.StartedAt)).ToList(),
        o.Refunds.Select(r => new RefundResponse(r.Id.Value, r.Amount.Value, r.Cause.ToString(), r.RequestedAt, r.CompletedAt)).ToList());
}

/// <summary>A Cart line that stopped an Order from being placed.</summary>
public sealed record OrderLineProblem(Guid ProductId, CartLineReason Reason, int? Availability);
