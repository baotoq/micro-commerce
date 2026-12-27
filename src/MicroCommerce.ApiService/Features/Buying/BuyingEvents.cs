using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying;

// Integration events about one Account's purchases (019 contracts/events.md). Each event ID follows from what
// happened, so a repeated publish carries the same one. They carry no address and no contact details.

/// <summary>A Checkout still awaits payment shortly before its payment window closes.</summary>
public sealed record CheckoutPaymentDueV1(string EventId, Guid AccountId, Guid CheckoutId, long Total, DateTimeOffset ExpiresAt)
{
    public const string Topic = "checkout-payment-due";

    public static string EventIdFor(CheckoutId id) => $"{Topic}:{id.Value}";
}

public sealed record CheckoutPaidV1(string EventId, Guid AccountId, Guid CheckoutId, long Total, DateTimeOffset PaidAt)
{
    public const string Topic = "checkout-paid";

    public static string EventIdFor(CheckoutId id) => $"{Topic}:{id.Value}";
}

public sealed record CheckoutExpiredV1(string EventId, Guid AccountId, Guid CheckoutId)
{
    public const string Topic = "checkout-expired";

    public static string EventIdFor(CheckoutId id) => $"{Topic}:{id.Value}";
}

public sealed record RefundCompletedV1(string EventId, Guid AccountId, Guid CheckoutId, Guid RefundId, long Amount)
{
    public const string Topic = "refund-completed";

    public static string EventIdFor(Guid refundId) => $"{Topic}:{refundId}";
}
