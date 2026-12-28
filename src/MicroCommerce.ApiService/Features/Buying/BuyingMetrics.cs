using System.Diagnostics.Metrics;
using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>What <see cref="BuyingMetrics"/> compares an Order with once a change to it is saved.</summary>
public sealed record OrderProgress(
    OrderStatus Status, IReadOnlyDictionary<PaymentAttemptId, PaymentAttemptStatus> Attempts, IReadOnlyDictionary<RefundId, bool> Refunds)
{
    public static OrderProgress Of(Order order) => new(
        order.Status,
        order.Attempts.ToDictionary(a => a.Id, a => a.Status),
        order.Refunds.ToDictionary(r => r.Id, r => r.CompletedAt is not null));
}

/// <summary>
/// Counts what happens to Orders, Payment Attempts and Refunds. Confirmations and activities can arrive
/// more than once, so it counts what a save changed, not the calls. The figures name no Account and no amount; the
/// database stays the source of truth.
/// </summary>
public sealed class BuyingMetrics
{
    public const string MeterName = "MicroCommerce.Buying";

    private readonly Counter<long> _orders;
    private readonly Counter<long> _attempts;
    private readonly Counter<long> _refunds;

    public BuyingMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _orders = meter.CreateCounter<long>("shop.orders", "{order}", "Orders that reached a status.");
        _attempts = meter.CreateCounter<long>("shop.payment_attempts", "{attempt}", "Payment Attempts that reached a status.");
        _refunds = meter.CreateCounter<long>("shop.refunds", "{refund}", "Refunds that were requested or completed.");
    }

    public void Placed() => _orders.Add(1, Status(OrderStatus.AwaitingPayment));

    /// <summary>Call it after the save, so that a change that was refused isn't counted.</summary>
    public void Changed(OrderProgress before, Order order)
    {
        if (order.Status != before.Status) _orders.Add(1, Status(order.Status));

        foreach (var attempt in order.Attempts)
        {
            if (!before.Attempts.TryGetValue(attempt.Id, out var status) || status != attempt.Status) _attempts.Add(1, Status(attempt.Status));
        }

        foreach (var refund in order.Refunds)
        {
            var known = before.Refunds.TryGetValue(refund.Id, out var completed);
            if (!known) _refunds.Add(1, Status("Requested"), Cause(refund));
            if (!completed && refund.CompletedAt is not null) _refunds.Add(1, Status("Completed"), Cause(refund));
        }
    }

    private static KeyValuePair<string, object?> Status(object status) => new("status", status.ToString());

    private static KeyValuePair<string, object?> Cause(Refund refund) => new("cause", refund.Cause.ToString());
}
