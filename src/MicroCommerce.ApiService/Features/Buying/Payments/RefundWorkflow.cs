using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Common;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

public sealed record RefundOrder(Guid CheckoutId, Guid RefundId, Guid AttemptId, long Amount);

/// <summary>
/// Asks the provider for a Refund until it accepts it, for as long as that takes, then records that it is
/// complete (009 FR-009). The Refund's ID keeps a repeated request from paying twice.
/// </summary>
[Workflow]
public sealed class RefundWorkflow
{
    // No limit on the attempts: money that was taken wrongly is always returned.
    private static readonly ActivityOptions Activity = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(30),
        RetryPolicy = new RetryPolicy { MaximumInterval = TimeSpan.FromMinutes(1) },
    };

    public static string WorkflowId(RefundId id) => $"refund-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(RefundOrder refund)
    {
        await Workflow.ExecuteActivityAsync((RefundActivities a) => a.RequestRefundAsync(refund), Activity);
        await Workflow.ExecuteActivityAsync((RefundActivities a) => a.CompleteRefundAsync(refund), Activity);
        await Workflow.ExecuteActivityAsync((RefundActivities a) => a.AnnounceRefundCompletedAsync(refund), Activity);
    }
}

public sealed class RefundActivities(
    IPaymentProvider provider, BuyingDbContext db, IIntegrationEventPublisher publisher, TimeProvider timeProvider, BuyingMetrics metrics,
    ILogger<RefundActivities> logger)
{
    [Activity]
    public Task RequestRefundAsync(RefundOrder refund) =>
        provider.RefundAsync(RefundId.From(refund.RefundId), PaymentAttemptId.From(refund.AttemptId), Money.From(refund.Amount), CancellationToken);

    [Activity]
    public async Task CompleteRefundAsync(RefundOrder refund)
    {
        var id = CheckoutId.From(refund.CheckoutId);
        var checkout = await db.Checkouts.SingleAsync(c => c.Id == id, CancellationToken);
        var before = CheckoutProgress.Of(checkout);
        checkout.CompleteRefund(RefundId.From(refund.RefundId), timeProvider.GetUtcNow());
        await db.SaveChangesAsync(CancellationToken);
        metrics.Changed(before, checkout);
        logger.LogInformation("Refund {RefundId} for Checkout {CheckoutId} is complete", refund.RefundId, refund.CheckoutId);
    }

    [Activity]
    public async Task AnnounceRefundCompletedAsync(RefundOrder refund)
    {
        var id = CheckoutId.From(refund.CheckoutId);
        var accountId = await db.Checkouts.AsNoTracking().Where(c => c.Id == id).Select(c => c.AccountId).SingleAsync(CancellationToken);
        await publisher.PublishAsync(RefundCompletedV1.Topic,
            new RefundCompletedV1(RefundCompletedV1.EventIdFor(refund.RefundId), accountId.Value, refund.CheckoutId, refund.RefundId, refund.Amount),
            CancellationToken);
    }

    private static CancellationToken CancellationToken =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
}
