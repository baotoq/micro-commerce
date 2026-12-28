using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying;

// Integration events about one Account's purchases. Each event ID follows from what
// happened, so a repeated publish carries the same one. They carry no address and no contact details.

/// <summary>An Order still awaits payment shortly before its payment window closes.</summary>
public sealed record OrderPaymentDueV1(string EventId, Guid AccountId, Guid OrderId, long Total, DateTimeOffset ExpiresAt)
{
    public const string Topic = "order-payment-due";

    public static string EventIdFor(OrderId id) => $"{Topic}:{id.Value}";
}

public sealed record OrderPaidV1(string EventId, Guid AccountId, Guid OrderId, long Total, DateTimeOffset PaidAt)
{
    public const string Topic = "order-paid";

    public static string EventIdFor(OrderId id) => $"{Topic}:{id.Value}";
}

public sealed record OrderCancelledV1(string EventId, Guid AccountId, Guid OrderId)
{
    public const string Topic = "order-cancelled";

    public static string EventIdFor(OrderId id) => $"{Topic}:{id.Value}";
}

public sealed record OrderDeliveredV1(string EventId, Guid AccountId, Guid OrderId)
{
    public const string Topic = "order-delivered";

    public static string EventIdFor(OrderId id) => $"{Topic}:{id.Value}";
}

public sealed record RefundCompletedV1(string EventId, Guid AccountId, Guid OrderId, Guid RefundId, long Amount)
{
    public const string Topic = "refund-completed";

    public static string EventIdFor(Guid refundId) => $"{Topic}:{refundId}";
}
