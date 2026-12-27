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

/// <summary>A Flash Sale started for Variants that an Account has in its Cart.</summary>
public sealed record CartFlashSaleStartedV1(
    string EventId, Guid AccountId, Guid FlashSaleId, DateTimeOffset EndsAt, IReadOnlyList<string> ProductNames)
{
    public const string Topic = "cart-flash-sale-started";

    public static string EventIdFor(Guid flashSaleId, AccountId accountId) => $"{Topic}:{flashSaleId}:{accountId.Value}";
}
