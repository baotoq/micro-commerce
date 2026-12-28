using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Common;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>What the workflow has to know before the Order is saved.</summary>
public sealed record PlacedOrder(Guid OrderId, Guid AccountId, long Total, DateTimeOffset ExpiresAt)
{
    public static PlacedOrder Of(Order order) => new(order.Id.Value, order.AccountId.Value, order.Total.Value, order.ExpiresAt);
}

/// <summary>
/// Owns an Order's payment window and what follows a Payment. It starts just before the Order is saved, so an
/// Order never exists without its timer, and it releases the stock even if that save failed. Its history names nobody.
/// </summary>
[Workflow]
public sealed class OrderWorkflow
{
    public const string TaskQueue = "buying";

    /// <summary>How long before the payment window closes the Buyer is reminded.</summary>
    public static readonly TimeSpan ReminderLead = TimeSpan.FromMinutes(5);

    /// <summary>How long Payment may be away when the payment window closes. The Reservations last longer than that.</summary>
    public static readonly TimeSpan CloseLimit = TimeSpan.FromMinutes(1);

    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    private bool _windowElapsed;
    private bool _paid;

    public static string WorkflowId(OrderId id) => $"order-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(PlacedOrder order)
    {
        var (orderId, _, _, expiresAt) = order;
        // Not awaited: whatever happens to these two, the payment window ends on time.
        using var stopOpening = CancellationTokenSource.CreateLinkedTokenSource(Workflow.CancellationToken);
        var opening = OpenPaymentAsync(order, stopOpening.Token);
        _ = RemindAsync(orderId, expiresAt);

        // A late start still ends on time.
        var remaining = Until(expiresAt);
        if (remaining > TimeSpan.Zero) await Workflow.WaitConditionAsync(() => _windowElapsed || _paid, remaining);

        // Payment decides whether the money came in time, and takes none for this Order from here on.
        if (!_paid)
        {
            // Opening after closing would let the Buyer pay a Cancelled Order.
#pragma warning disable S6966, CA1849, VSTHRD103 // CancelAsync leaves the workflow's own scheduler, and the workflow would hang.
            stopOpening.Cancel();
#pragma warning restore S6966, CA1849, VSTHRD103
            await opening;
            await ClosePaymentAsync(orderId);
        }

        // Cancelling refuses a Paid Order, so one whose signal never arrived is still found here.
        if (_paid || !await Workflow.ExecuteActivityAsync((OrderActivities a) => a.CancelOrderAsync(orderId), Activity))
        {
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.ConsumeReservationsAsync(orderId), Activity);
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.AnnounceOrderPaidAsync(orderId), Activity);
            return;
        }

        await Workflow.ExecuteActivityAsync((OrderActivities a) => a.ReleaseReservationsAsync(orderId), Activity);
        await Workflow.ExecuteActivityAsync((OrderActivities a) => a.AnnounceOrderCancelledAsync(orderId), Activity);
    }

    private static TimeSpan Until(DateTimeOffset time) => time - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);

    /// <summary>Tried again for as long as the Buyer can pay: an Order can be placed while Payment is away.</summary>
    private static async Task OpenPaymentAsync(PlacedOrder order, CancellationToken stop)
    {
        var remaining = Until(order.ExpiresAt);
        if (remaining <= TimeSpan.Zero) return;
        try
        {
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.OpenPaymentAsync(order), new()
            {
                StartToCloseTimeout = TimeSpan.FromSeconds(10),
                ScheduleToCloseTimeout = remaining,
                CancellationToken = stop,
                // A call that is under way finishes first. One that waits for its next try ends at once.
                CancellationType = ActivityCancellationType.WaitCancellationCompleted,
                RetryPolicy = new RetryPolicy { MaximumInterval = TimeSpan.FromSeconds(10) },
            });
        }
        catch (ActivityFailureException)
        {
            // Payment was away until the payment window closed, or the Order couldn't be saved.
        }
    }

    private static async Task ClosePaymentAsync(Guid orderId)
    {
        try
        {
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.ClosePaymentAsync(orderId), new()
            {
                StartToCloseTimeout = TimeSpan.FromSeconds(10),
                ScheduleToCloseTimeout = CloseLimit,
                RetryPolicy = new RetryPolicy { MaximumInterval = TimeSpan.FromSeconds(5) },
            });
        }
        catch (ActivityFailureException)
        {
            // The stock can't wait for Payment for ever. If the Order was paid after all, its event brings the money back.
        }
    }

    private async Task RemindAsync(Guid orderId, DateTimeOffset expiresAt)
    {
        // A payment window this short needs no reminder.
        var wait = Until(expiresAt) - ReminderLead;
        if (wait <= TimeSpan.Zero) return;

        await Workflow.DelayAsync(wait);
        if (_paid || _windowElapsed) return;
        try
        {
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.AnnouncePaymentDueAsync(orderId),
                new() { StartToCloseTimeout = TimeSpan.FromSeconds(30), ScheduleToCloseTimeout = ReminderLead });
        }
        catch (ActivityFailureException)
        {
            // The message broker was away until the payment window closed.
        }
    }

    /// <summary>Ends the wait early: the Order couldn't be saved.</summary>
    [WorkflowSignal]
    public Task PaymentWindowElapsedAsync()
    {
        _windowElapsed = true;
        return Task.CompletedTask;
    }

    /// <summary>The Order was saved as Paid.</summary>
    [WorkflowSignal]
    public Task PaidAsync()
    {
        _paid = true;
        return Task.CompletedTask;
    }
}

/// <summary>The workflow's side effects. Temporal can run each more than once, so each is idempotent (Principle V).</summary>
public sealed class OrderActivities(
    BuyingDbContext db, IPaymentClient payments, IStockReservations reservations, IIntegrationEventPublisher publisher, BuyingMetrics metrics,
    ILogger<OrderActivities> logger)
{
    [Activity]
    public Task OpenPaymentAsync(PlacedOrder order) => payments.OpenAsync(
        OrderId.From(order.OrderId), AccountId.From(order.AccountId), Money.From(order.Total), order.ExpiresAt, CancellationToken);

    /// <summary>Ends the Order's payment. When it was paid just in time, the Order is Paid, even if the event isn't here yet.</summary>
    [Activity]
    public async Task ClosePaymentAsync(Guid orderId)
    {
        var id = OrderId.From(orderId);
        if (await payments.CloseAsync(id, CancellationToken) is not { } paidAt) return;

        var order = await db.Orders.SingleAsync(o => o.Id == id, CancellationToken);
        var before = order.Status;
        order.Pay(paidAt);
        // The event at the same moment makes this fail, and Temporal runs it again.
        await db.SaveChangesAsync(CancellationToken);
        metrics.Changed(before, order);
    }

    /// <summary>Returns false when the Order was paid, so its stock must not be released.</summary>
    [Activity]
    public async Task<bool> CancelOrderAsync(Guid orderId)
    {
        var id = OrderId.From(orderId);
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == id, CancellationToken);
        if (order is null)
        {
            logger.LogWarning("Order {OrderId} was never saved; only its Reservations are released", orderId);
            return true;
        }

        var before = order.Status;
        order.Cancel();
        // A Payment at the same moment makes this fail, and Temporal runs it again.
        await db.SaveChangesAsync(CancellationToken);
        metrics.Changed(before, order);
        if (order.Status != OrderStatus.Cancelled) return false;
        logger.LogInformation("Order {OrderId} cancelled: it wasn't paid in time", orderId);
        return true;
    }

    [Activity]
    public Task ReleaseReservationsAsync(Guid orderId) =>
        reservations.ReleaseAsync(OrderId.From(orderId), CancellationToken);

    [Activity]
    public Task ConsumeReservationsAsync(Guid orderId) =>
        reservations.ConsumeAsync(OrderId.From(orderId), CancellationToken);

    [Activity]
    public async Task AnnouncePaymentDueAsync(Guid orderId)
    {
        if (await FindAsync(orderId) is not { Status: OrderStatus.AwaitingPayment } o) return;
        await publisher.PublishAsync(OrderPaymentDueV1.Topic,
            new OrderPaymentDueV1(OrderPaymentDueV1.EventIdFor(o.Id), o.AccountId.Value, orderId, o.Total.Value, o.ExpiresAt), CancellationToken);
    }

    [Activity]
    public async Task AnnounceOrderPaidAsync(Guid orderId)
    {
        if (await FindAsync(orderId) is not { PaidAt: { } paidAt } o) return;
        await publisher.PublishAsync(OrderPaidV1.Topic,
            new OrderPaidV1(OrderPaidV1.EventIdFor(o.Id), o.AccountId.Value, orderId, o.Total.Value, paidAt), CancellationToken);
    }

    [Activity]
    public async Task AnnounceOrderCancelledAsync(Guid orderId)
    {
        // It may never have been saved.
        if (await FindAsync(orderId) is not { Status: OrderStatus.Cancelled } o) return;
        await publisher.PublishAsync(OrderCancelledV1.Topic,
            new OrderCancelledV1(OrderCancelledV1.EventIdFor(o.Id), o.AccountId.Value, orderId), CancellationToken);
    }

    private Task<Order?> FindAsync(Guid orderId)
    {
        var id = OrderId.From(orderId);
        return db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, CancellationToken);
    }

    private static CancellationToken CancellationToken =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
}
