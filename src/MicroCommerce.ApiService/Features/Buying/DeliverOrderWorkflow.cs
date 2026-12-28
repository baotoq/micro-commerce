using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>Marks a Paid Order as Delivered, then announces it until the message broker takes it (042 FR-008).</summary>
[Workflow]
public sealed class DeliverOrderWorkflow
{
    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    public static string WorkflowId(OrderId id) => $"deliver-order-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(Guid orderId)
    {
        await Workflow.ExecuteActivityAsync((DeliverOrderActivities a) => a.DeliverOrderAsync(orderId), Activity);
        await Workflow.ExecuteActivityAsync((DeliverOrderActivities a) => a.AnnounceOrderDeliveredAsync(orderId), Activity);
    }
}

public sealed class DeliverOrderActivities(
    BuyingDbContext db, IIntegrationEventPublisher publisher, TimeProvider timeProvider, BuyingMetrics metrics, ILogger<DeliverOrderActivities> logger)
{
    [Activity]
    public async Task DeliverOrderAsync(Guid orderId)
    {
        var id = OrderId.From(orderId);
        var order = await db.Orders.SingleAsync(o => o.Id == id, CancellationToken);
        var before = OrderProgress.Of(order);
        order.Deliver(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(CancellationToken);
        metrics.Changed(before, order);
        logger.LogInformation("Order {OrderId} is Delivered", orderId);
    }

    [Activity]
    public async Task AnnounceOrderDeliveredAsync(Guid orderId)
    {
        var id = OrderId.From(orderId);
        var accountId = await db.Orders.AsNoTracking().Where(o => o.Id == id).Select(o => o.AccountId).SingleAsync(CancellationToken);
        await publisher.PublishAsync(OrderDeliveredV1.Topic,
            new OrderDeliveredV1(OrderDeliveredV1.EventIdFor(id), accountId.Value, orderId), CancellationToken);
    }

    private static CancellationToken CancellationToken =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
}
