using FastEndpoints;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <param name="RedirectUrl">The provider's page, where the Buyer approves or declines.</param>
public sealed record PaymentAttemptStarted(Guid AttemptId, string RedirectUrl);

/// <summary>
/// Starts a Payment Attempt for the Buyer's own Checkout (009 FR-001). The provider comes first: when it can't
/// be reached, the Checkout stays as it was. When saving fails instead, nobody ever learns the page's address.
/// </summary>
public sealed class StartPaymentAttemptEndpoint(
    ICurrentAccount currentAccount,
    BuyingDbContext db,
    IPaymentProvider provider,
    TimeProvider timeProvider,
    BuyingMetrics metrics,
    ILogger<StartPaymentAttemptEndpoint> logger) : Endpoint<GetCheckoutRequest, PaymentAttemptStarted>
{
    public override void Configure()
    {
        Post("/checkouts/{id}/payment-attempts");
        Summary(s =>
        {
            s.Summary = "Start paying one of the signed-in Buyer's Checkouts";
            s.Responses[201] = "The attempt was started; an earlier one in progress was abandoned.";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "No such Checkout among the Buyer's own.";
            s.Responses[409] = "checkout-paid or checkout-expired.";
            s.Responses[503] = "payment-unavailable: the payment provider can't be reached.";
        });
    }

    public override async Task HandleAsync(GetCheckoutRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var id = CheckoutId.From(req.Id);
        var attemptId = PaymentAttemptId.New();
        string? redirectUrl = null;
        for (var tries = 1; ; tries++)
        {
            var checkout = await db.Checkouts.SingleOrDefaultAsync(c => c.Id == id && c.AccountId == account.Id, ct);
            if (checkout is null)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            if (!checkout.CanBePaid(timeProvider.GetUtcNow()))
            {
                await Send.ResultAsync(Problems.Conflict(checkout.Status == CheckoutStatus.Paid ? Problems.CheckoutPaid : Problems.CheckoutExpired));
                return;
            }

            try
            {
                redirectUrl ??= await provider.StartAsync(new PaymentRequest(attemptId, checkout.Total, $"/checkouts/{req.Id}"), ct);
            }
            catch (PaymentProviderUnavailableException e)
            {
                logger.LogWarning(e, "No Payment Attempt could be started for Checkout {CheckoutId}", id);
                await Send.ResultAsync(Problems.PaymentUnavailableResult());
                return;
            }

            // Asking the provider took time, so the payment window may have closed.
            var now = timeProvider.GetUtcNow();
            if (!checkout.CanBePaid(now)) continue;
            var before = CheckoutProgress.Of(checkout);
            checkout.StartAttempt(attemptId, now);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (tries < ReceiveConfirmationEndpoint.MaxTries)
            {
                db.ChangeTracker.Clear();
                continue;
            }

            metrics.Changed(before, checkout);
            logger.LogInformation("Payment Attempt {AttemptId} started for Checkout {CheckoutId}", attemptId, id);
            await Send.ResponseAsync(new PaymentAttemptStarted(attemptId.Value, redirectUrl), StatusCodes.Status201Created, ct);
            return;
        }
    }
}
