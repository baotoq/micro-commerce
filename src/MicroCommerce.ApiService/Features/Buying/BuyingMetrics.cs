using System.Diagnostics.Metrics;
using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>What <see cref="BuyingMetrics"/> compares a Checkout with once a change to it is saved.</summary>
public sealed record CheckoutProgress(
    CheckoutStatus Status, IReadOnlyDictionary<PaymentAttemptId, PaymentAttemptStatus> Attempts, IReadOnlyDictionary<RefundId, bool> Refunds)
{
    public static CheckoutProgress Of(Checkout checkout) => new(
        checkout.Status,
        checkout.Attempts.ToDictionary(a => a.Id, a => a.Status),
        checkout.Refunds.ToDictionary(r => r.Id, r => r.CompletedAt is not null));
}

/// <summary>
/// Counts what happens to Checkouts, Payment Attempts and Refunds (035). Confirmations and activities can arrive
/// more than once, so it counts what a save changed, not the calls. The figures name no Account and no amount; the
/// database stays the source of truth.
/// </summary>
public sealed class BuyingMetrics
{
    public const string MeterName = "MicroCommerce.Buying";

    private readonly Counter<long> _checkouts;
    private readonly Counter<long> _orders;
    private readonly Counter<long> _attempts;
    private readonly Counter<long> _refunds;

    public BuyingMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _checkouts = meter.CreateCounter<long>("marketplace.checkouts", "{checkout}", "Checkouts that reached a status.");
        _orders = meter.CreateCounter<long>("marketplace.orders", "{order}", "Orders of Paid Checkouts, one per Merchant.");
        _attempts = meter.CreateCounter<long>("marketplace.payment_attempts", "{attempt}", "Payment Attempts that reached a status.");
        _refunds = meter.CreateCounter<long>("marketplace.refunds", "{refund}", "Refunds that were requested or completed.");
    }

    public void Placed() => _checkouts.Add(1, Status(CheckoutStatus.AwaitingPayment));

    /// <summary>Call it after the save, so that a change that was refused isn't counted.</summary>
    public void Changed(CheckoutProgress before, Checkout checkout)
    {
        if (checkout.Status != before.Status)
        {
            _checkouts.Add(1, Status(checkout.Status));
            if (checkout.Status == CheckoutStatus.Paid) _orders.Add(checkout.Merchants.Count);
        }

        foreach (var attempt in checkout.Attempts)
        {
            if (!before.Attempts.TryGetValue(attempt.Id, out var status) || status != attempt.Status) _attempts.Add(1, Status(attempt.Status));
        }

        foreach (var refund in checkout.Refunds)
        {
            var known = before.Refunds.TryGetValue(refund.Id, out var completed);
            if (!known) _refunds.Add(1, Status("Requested"), Cause(refund));
            if (!completed && refund.CompletedAt is not null) _refunds.Add(1, Status("Completed"), Cause(refund));
        }
    }

    private static KeyValuePair<string, object?> Status(object status) => new("status", status.ToString());

    private static KeyValuePair<string, object?> Cause(Refund refund) => new("cause", refund.Cause.ToString());
}
