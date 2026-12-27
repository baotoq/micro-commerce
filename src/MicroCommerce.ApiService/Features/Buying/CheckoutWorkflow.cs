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
/// Owns a Checkout's payment window (008 FR-011) and what follows a Payment (009 FR-004). It starts just before the Checkout is saved, so a
/// Checkout never exists without its timer, and it releases the stock even if that save failed
/// (008 plan R3, R4). Its history holds IDs and times only (008 FR-015).
/// </summary>
[Workflow]
public sealed class CheckoutWorkflow
{
    public const string TaskQueue = "buying";

    /// <summary>How long before the payment window closes the Buyer is reminded (019 FR-001).</summary>
    public static readonly TimeSpan ReminderLead = TimeSpan.FromMinutes(5);

    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    private bool _windowElapsed;
    private bool _paid;

    public static string WorkflowId(CheckoutId id) => $"checkout-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(Guid checkoutId, DateTimeOffset expiresAt)
    {
        // Not awaited: whatever happens to the reminder, the payment window ends on time. The patch lets Checkouts
        // that were waiting before reminders existed carry on.
        if (Workflow.Patched("payment-reminder")) _ = RemindAsync(checkoutId, expiresAt);

        // A late start still ends on time.
        var remaining = expiresAt - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
        if (remaining > TimeSpan.Zero) await Workflow.WaitConditionAsync(() => _windowElapsed || _paid, remaining);

        // Expiring refuses a Paid Checkout, so a Payment whose signal never arrived is still found here.
        if (_paid || !await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ExpireCheckoutAsync(checkoutId), Activity))
        {
            await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ConsumeReservationsAsync(checkoutId), Activity);
            await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.AnnounceCheckoutPaidAsync(checkoutId), Activity);
            return;
        }

        await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ReleaseReservationsAsync(checkoutId), Activity);
        await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.AnnounceCheckoutExpiredAsync(checkoutId), Activity);
    }

    private async Task RemindAsync(Guid checkoutId, DateTimeOffset expiresAt)
    {
        // A payment window this short needs no reminder.
        var wait = expiresAt - ReminderLead - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
        if (wait <= TimeSpan.Zero) return;

        await Workflow.DelayAsync(wait);
        if (_paid || _windowElapsed) return;
        try
        {
            await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.AnnouncePaymentDueAsync(checkoutId),
                new() { StartToCloseTimeout = TimeSpan.FromSeconds(30), ScheduleToCloseTimeout = ReminderLead });
        }
        catch (ActivityFailureException)
        {
            // The message broker was away until the payment window closed.
        }
    }

    /// <summary>Ends the wait early: the Checkout couldn't be saved.</summary>
    [WorkflowSignal]
    public Task PaymentWindowElapsedAsync()
    {
        _windowElapsed = true;
        return Task.CompletedTask;
    }

    /// <summary>The Checkout was saved as Paid.</summary>
    [WorkflowSignal]
    public Task PaidAsync()
    {
        _paid = true;
        return Task.CompletedTask;
    }
}

/// <summary>The workflow's side effects. Temporal can run each more than once, so each is idempotent (Principle V).</summary>
public sealed class CheckoutActivities(
    BuyingDbContext db, IStockReservations reservations, IIntegrationEventPublisher publisher, BuyingMetrics metrics, ILogger<CheckoutActivities> logger)
{
    /// <summary>Returns false when the Checkout is Paid, so its stock must not be released.</summary>
    [Activity]
    public async Task<bool> ExpireCheckoutAsync(Guid checkoutId)
    {
        var id = CheckoutId.From(checkoutId);
        var checkout = await db.Checkouts.SingleOrDefaultAsync(c => c.Id == id, CancellationToken);
        if (checkout is null)
        {
            logger.LogWarning("Checkout {CheckoutId} was never saved; only its Reservations are released", checkoutId);
            return true;
        }

        var before = CheckoutProgress.Of(checkout);
        checkout.Expire();
        // A Payment at the same moment makes this fail, and Temporal runs it again.
        await db.SaveChangesAsync(CancellationToken);
        metrics.Changed(before, checkout);
        if (checkout.Status == CheckoutStatus.Paid) return false;
        logger.LogInformation("Checkout {CheckoutId} expired", checkoutId);
        return true;
    }

    [Activity]
    public Task ReleaseReservationsAsync(Guid checkoutId) =>
        reservations.ReleaseAsync(CheckoutId.From(checkoutId), CancellationToken);

    [Activity]
    public Task ConsumeReservationsAsync(Guid checkoutId) =>
        reservations.ConsumeAsync(CheckoutId.From(checkoutId), CancellationToken);

    [Activity]
    public async Task AnnouncePaymentDueAsync(Guid checkoutId)
    {
        if (await FindAsync(checkoutId) is not { Status: CheckoutStatus.AwaitingPayment } c) return;
        await publisher.PublishAsync(CheckoutPaymentDueV1.Topic,
            new CheckoutPaymentDueV1(CheckoutPaymentDueV1.EventIdFor(c.Id), c.AccountId.Value, checkoutId, c.Total.Value, c.ExpiresAt), CancellationToken);
    }

    [Activity]
    public async Task AnnounceCheckoutPaidAsync(Guid checkoutId)
    {
        if (await FindAsync(checkoutId) is not { PaidAt: { } paidAt } c) return;
        await publisher.PublishAsync(CheckoutPaidV1.Topic,
            new CheckoutPaidV1(CheckoutPaidV1.EventIdFor(c.Id), c.AccountId.Value, checkoutId, c.Total.Value, paidAt), CancellationToken);
    }

    [Activity]
    public async Task AnnounceCheckoutExpiredAsync(Guid checkoutId)
    {
        // It may never have been saved.
        if (await FindAsync(checkoutId) is not { Status: CheckoutStatus.Expired } c) return;
        await publisher.PublishAsync(CheckoutExpiredV1.Topic,
            new CheckoutExpiredV1(CheckoutExpiredV1.EventIdFor(c.Id), c.AccountId.Value, checkoutId), CancellationToken);
    }

    private Task<Checkout?> FindAsync(Guid checkoutId)
    {
        var id = CheckoutId.From(checkoutId);
        return db.Checkouts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, CancellationToken);
    }

    private static CancellationToken CancellationToken =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
}
