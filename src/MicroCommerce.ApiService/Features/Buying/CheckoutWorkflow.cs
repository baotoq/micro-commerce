using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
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

    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    private bool _windowElapsed;
    private bool _paid;

    public static string WorkflowId(CheckoutId id) => $"checkout-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(Guid checkoutId, DateTimeOffset expiresAt)
    {
        // A late start still ends on time.
        var remaining = expiresAt - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
        if (remaining > TimeSpan.Zero) await Workflow.WaitConditionAsync(() => _windowElapsed || _paid, remaining);

        // Expiring refuses a Paid Checkout, so a Payment whose signal never arrived is still found here.
        if (_paid || !await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ExpireCheckoutAsync(checkoutId), Activity))
        {
            await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ConsumeReservationsAsync(checkoutId), Activity);
            return;
        }

        await Workflow.ExecuteActivityAsync((CheckoutActivities a) => a.ReleaseReservationsAsync(checkoutId), Activity);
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
public sealed class CheckoutActivities(BuyingDbContext db, IStockReservations reservations, BuyingMetrics metrics, ILogger<CheckoutActivities> logger)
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

    private static CancellationToken CancellationToken =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
}
