using System.Text.Json;
using FastEndpoints;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <summary>The confirmation as it was sent: the signature covers these exact characters.</summary>
public sealed class SignedConfirmation : IPlainTextRequest
{
    public string Content { get; set; } = "";
}

/// <summary>
/// The provider reports the result of a Payment Attempt here; nothing else decides whether a Checkout is Paid
/// (009 FR-006). It repeats a confirmation until it gets a 2xx, so every step can run again: a crash after the
/// save is made good by the next delivery.
/// </summary>
public sealed class ReceiveConfirmationEndpoint(
    BuyingDbContext db,
    ITemporalClient temporal,
    IOptions<PaymentsOptions> options,
    TimeProvider timeProvider,
    BuyingMetrics metrics,
    ILogger<ReceiveConfirmationEndpoint> logger) : Endpoint<SignedConfirmation>
{
    /// <summary>How often a change is tried again when the Checkout changed at the same moment.</summary>
    internal const int MaxTries = 5;

    public override void Configure()
    {
        Post("/payments/confirmations");
        // Public: the signature takes the place of a token.
        AllowAnonymous();
        Summary(s =>
        {
            s.Summary = "The payment provider confirms or declines a Payment Attempt";
            s.Responses[204] = "Recorded, now or before.";
            s.Responses[400] = "The body isn't a confirmation.";
            s.Responses[401] = "The signature isn't the provider's.";
            s.Responses[404] = "No such Payment Attempt.";
            s.Responses[503] = "payment-unavailable: recorded, but not acted on yet. Send it again.";
        });
    }

    public override async Task HandleAsync(SignedConfirmation req, CancellationToken ct)
    {
        if (!ConfirmationSignature.IsValid(req.Content, HttpContext.Request.Headers[ConfirmationSignature.Header], options.Value.ConfirmationKey))
        {
            logger.LogWarning("A payment confirmation without the provider's signature was refused");
            await Send.UnauthorizedAsync(ct);
            return;
        }

        if (Parse(req.Content) is not { } confirmation)
        {
            await Send.ResultAsync(TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "The body isn't a confirmation."));
            return;
        }

        var attemptId = PaymentAttemptId.From(confirmation.AttemptId);
        if (await RecordAsync(attemptId, confirmation, ct) is not { } checkout)
        {
            logger.LogError("A confirmation named Payment Attempt {AttemptId}, which doesn't exist", attemptId);
            await Send.NotFoundAsync(ct);
            return;
        }

        try
        {
            await FollowUpAsync(checkout, attemptId, ct);
        }
        catch (RpcException e)
        {
            logger.LogError(e, "Payment Attempt {AttemptId} is recorded, but its follow-up couldn't be started", attemptId);
            await Send.ResultAsync(Problems.PaymentUnavailableResult());
            return;
        }

        await Send.NoContentAsync(ct);
    }

    private static PaymentConfirmation? Parse(string body)
    {
        try
        {
            var confirmation = JsonSerializer.Deserialize<PaymentConfirmation>(body, JsonSerializerOptions.Web);
            return confirmation is { Amount: > 0 and <= Money.MaxValue } && confirmation.AttemptId != Guid.Empty && Enum.IsDefined(confirmation.Result)
                ? confirmation
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<Checkout?> RecordAsync(PaymentAttemptId attemptId, PaymentConfirmation confirmation, CancellationToken ct)
    {
        for (var tries = 1; ; tries++)
        {
            var checkout = await db.Checkouts.SingleOrDefaultAsync(c => c.Attempts.Any(a => a.Id == attemptId), ct);
            if (checkout is null) return null;

            var before = CheckoutProgress.Of(checkout);
            if (confirmation.Result == PaymentResult.Approved) checkout.ConfirmAttempt(attemptId, Money.From(confirmation.Amount), timeProvider.GetUtcNow());
            else checkout.FailAttempt(attemptId);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (tries < MaxTries)
            {
                // It expired, or another attempt was confirmed, at the same moment. Decide again from what is there now.
                db.ChangeTracker.Clear();
                continue;
            }

            metrics.Changed(before, checkout);
            logger.LogInformation("Payment Attempt {AttemptId} of Checkout {CheckoutId} was {Result}; the Checkout is {Status}",
                attemptId, checkout.Id, confirmation.Result, checkout.Status);
            return checkout;
        }
    }

    /// <summary>Starts what the confirmation leads to. Both are safe to start again.</summary>
    private async Task FollowUpAsync(Checkout checkout, PaymentAttemptId attemptId, CancellationToken ct)
    {
        var rpc = new RpcOptions { CancellationToken = ct, Timeout = TimeSpan.FromSeconds(10) };
        if (checkout.Attempts.Single(a => a.Id == attemptId).Status == PaymentAttemptStatus.Succeeded)
        {
            try
            {
                await temporal.GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(checkout.Id))
                    .SignalAsync(wf => wf.PaidAsync(), new() { Rpc = rpc });
            }
            catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
            {
                // It already dealt with the Payment and ended.
            }
        }

        if (checkout.Refunds.SingleOrDefault(r => r.AttemptId == attemptId) is { CompletedAt: null } refund)
        {
            logger.LogWarning("Refund {RefundId} of {Amount} for Checkout {CheckoutId}: {Cause}", refund.Id, refund.Amount, checkout.Id, refund.Cause);
            try
            {
                await temporal.StartWorkflowAsync(
                    (RefundWorkflow wf) => wf.RunAsync(new RefundOrder(checkout.Id.Value, refund.Id.Value, attemptId.Value, refund.Amount.Value)),
                    new WorkflowOptions(RefundWorkflow.WorkflowId(refund.Id), CheckoutWorkflow.TaskQueue)
                    {
                        IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
                        Rpc = rpc,
                    });
            }
            catch (WorkflowAlreadyStartedException)
            {
                // An earlier delivery of this confirmation started it.
            }
        }
    }
}
