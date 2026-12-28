using System.Diagnostics.Metrics;
using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>
/// Counts what happens to Orders. Events and activities can arrive more than once, so it counts what a save changed, not the
/// calls. The figures name no Account and no amount; the database stays the source of truth.
/// </summary>
public sealed class BuyingMetrics
{
    public const string MeterName = "MicroCommerce.Buying";

    private readonly Counter<long> _orders;

    public BuyingMetrics(IMeterFactory meters) =>
        _orders = meters.Create(MeterName).CreateCounter<long>("shop.orders", "{order}", "Orders that reached a status.");

    public void Placed() => Reached(OrderStatus.AwaitingPayment);

    /// <summary>Call it after the save, so that a change that was refused isn't counted.</summary>
    public void Changed(OrderStatus before, Order order)
    {
        if (order.Status != before) Reached(order.Status);
    }

    private void Reached(OrderStatus status) => _orders.Add(1, new KeyValuePair<string, object?>("status", status.ToString()));
}
