using System.Diagnostics.Metrics;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.UnitTests.Features.Buying;

/// <summary>Every status counts once, however often the change that led to it is repeated (035).</summary>
public sealed class BuyingMetricsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().AddSingleton<BuyingMetrics>().BuildServiceProvider();
    private readonly MeterListener _listener = new();
    private readonly List<string> _counted = [];
    private readonly BuyingMetrics _metrics;

    public BuyingMetricsTests()
    {
        // Tests run in parallel, so only this one's meter is listened to.
        var factory = _services.GetRequiredService<IMeterFactory>();
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == BuyingMetrics.MeterName && instrument.Meter.Scope == factory) listener.EnableMeasurementEvents(instrument);
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            _counted.Add(string.Join(' ', [instrument.Name["shop.".Length..], value, .. tags.ToArray().Select(t => t.Value)])));
        _listener.Start();
        _metrics = _services.GetRequiredService<BuyingMetrics>();
    }

    public void Dispose()
    {
        _listener.Dispose();
        _services.Dispose();
    }

    [Fact]
    public void A_paid_order_counts_once()
    {
        var order = Place();
        _metrics.Placed();
        var attempt = PaymentAttemptId.New();

        Change(order, c => c.StartAttempt(attempt, Now));
        Change(order, c => c.ConfirmAttempt(attempt, c.Total, Now));
        Change(order, c => c.ConfirmAttempt(attempt, c.Total, Now));

        _counted.ShouldBe(
            ["orders 1 AwaitingPayment", "payment_attempts 1 InProgress", "orders 1 Paid", "payment_attempts 1 Succeeded"]);
    }

    [Fact]
    public void A_declined_payment_counts_once()
    {
        var order = Place();
        var attempt = PaymentAttemptId.New();
        order.StartAttempt(attempt, Now);

        Change(order, c => c.FailAttempt(attempt));
        Change(order, c => c.FailAttempt(attempt));

        _counted.ShouldBe(["payment_attempts 1 Failed"]);
    }

    [Fact]
    public void Money_that_arrives_too_late_counts_as_a_refund_when_requested_and_when_completed()
    {
        var order = Place();
        var attempt = PaymentAttemptId.New();
        order.StartAttempt(attempt, Now);

        Change(order, c => c.ConfirmAttempt(attempt, c.Total, c.ExpiresAt));
        var refund = order.Refunds.Single().Id;
        Change(order, c => c.CompleteRefund(refund, Now));
        Change(order, c => c.CompleteRefund(refund, Now));
        Change(order, c => c.Cancel());

        _counted.ShouldBe(
        [
            "orders 1 Cancelled", "payment_attempts 1 Abandoned",
            "refunds 1 Requested OrderCancelled", "refunds 1 Completed OrderCancelled",
        ]);
    }

    private void Change(Order order, Action<Order> change)
    {
        var before = OrderProgress.Of(order);
        change(order);
        _metrics.Changed(before, order);
    }

    private static Order Place() => Order.Place(
        OrderId.New(),
        AccountId.From(Guid.NewGuid()),
        new DeliveryAddress("Bea Buyer", "0901 234 567", "12 Lê Lợi", "Bến Thành", "Hồ Chí Minh"),
        [new PurchaseLine(ProductId.New(), "Product", Money.From(1_000), 1)],
        Money.From(30_000), Now, TimeSpan.FromMinutes(15));
}
