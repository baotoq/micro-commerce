using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>
/// Owns an Order's payment window and what follows a Payment. It starts just before the Order is saved, so an
/// Order never exists without its timer, and it releases the stock even if that save failed. Its history holds IDs and times only.
/// </summary>
[Workflow]
public sealed class OrderWorkflow
{
    public const string TaskQueue = "buying";

    /// <summary>How long before the payment window closes the Buyer is reminded.</summary>
    public static readonly TimeSpan ReminderLead = TimeSpan.FromMinutes(5);

    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    private bool _windowElapsed;
    private bool _paid;

    public static string WorkflowId(OrderId id) => $"order-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(Guid orderId, DateTimeOffset expiresAt)
    {
        // Not awaited: whatever happens to the reminder, the payment window ends on time.
        _ = RemindAsync(orderId, expiresAt);

        // A late start still ends on time.
        var remaining = expiresAt - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
        if (remaining > TimeSpan.Zero) await Workflow.WaitConditionAsync(() => _windowElapsed || _paid, remaining);

        // Cancelling refuses a Paid Order, so a Payment whose signal never arrived is still found here.
        if (_paid || !await Workflow.ExecuteActivityAsync((OrderActivities a) => a.CancelOrderAsync(orderId), Activity))
        {
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.ConsumeReservationsAsync(orderId), Activity);
            await Workflow.ExecuteActivityAsync((OrderActivities a) => a.AnnounceOrderPaidAsync(orderId), Activity);
            return;
        }

        await Workflow.ExecuteActivityAsync((OrderActivities a) => a.ReleaseReservationsAsync(orderId), Activity);
        await Workflow.ExecuteActivityAsync((OrderActivities a) => a.AnnounceOrderCancelledAsync(orderId), Activity);
    }

    private async Task RemindAsync(Guid orderId, DateTimeOffset expiresAt)
    {
        // A payment window this short needs no reminder.
        var wait = expiresAt - ReminderLead - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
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
    BuyingDbContext db, IStockReservations reservations, IIntegrationEventPublisher publisher, BuyingMetrics metrics, ILogger<OrderActivities> logger)
{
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

        var before = OrderProgress.Of(order);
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
