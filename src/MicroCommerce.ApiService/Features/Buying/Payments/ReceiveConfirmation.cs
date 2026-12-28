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
using Order = MicroCommerce.Domain.Buying.Order;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <summary>The confirmation as it was sent: the signature covers these exact characters.</summary>
public sealed class SignedConfirmation : IPlainTextRequest
{
    public string Content { get; set; } = "";
}

/// <summary>
/// The provider reports the result of a Payment Attempt here; nothing else decides whether an Order is Paid
///. It repeats a confirmation until it gets a 2xx, so every step can run again: a crash after the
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
    /// <summary>How often a change is tried again when the Order changed at the same moment.</summary>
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
        if (await RecordAsync(attemptId, confirmation, ct) is not { } order)
        {
            logger.LogError("A confirmation named Payment Attempt {AttemptId}, which doesn't exist", attemptId);
            await Send.NotFoundAsync(ct);
            return;
        }

        try
        {
            await FollowUpAsync(order, attemptId, ct);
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

    private async Task<Order?> RecordAsync(PaymentAttemptId attemptId, PaymentConfirmation confirmation, CancellationToken ct)
    {
        for (var tries = 1; ; tries++)
        {
            var order = await db.Orders.SingleOrDefaultAsync(o => o.Attempts.Any(a => a.Id == attemptId), ct);
            if (order is null) return null;

            var before = OrderProgress.Of(order);
            if (confirmation.Result == PaymentResult.Approved) order.ConfirmAttempt(attemptId, Money.From(confirmation.Amount), timeProvider.GetUtcNow());
            else order.FailAttempt(attemptId);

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

            metrics.Changed(before, order);
            logger.LogInformation("Payment Attempt {AttemptId} of Order {OrderId} was {Result}; the Order is {Status}",
                attemptId, order.Id, confirmation.Result, order.Status);
            return order;
        }
    }

    /// <summary>Starts what the confirmation leads to. Both are safe to start again.</summary>
    private async Task FollowUpAsync(Order order, PaymentAttemptId attemptId, CancellationToken ct)
    {
        var rpc = new RpcOptions { CancellationToken = ct, Timeout = TimeSpan.FromSeconds(10) };
        if (order.Attempts.Single(a => a.Id == attemptId).Status == PaymentAttemptStatus.Succeeded)
        {
            try
            {
                await temporal.GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(order.Id))
                    .SignalAsync(wf => wf.PaidAsync(), new() { Rpc = rpc });
            }
            catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
            {
                // It already dealt with the Payment and ended.
            }
        }

        if (order.Refunds.SingleOrDefault(r => r.AttemptId == attemptId) is { CompletedAt: null } refund)
        {
            logger.LogWarning("Refund {RefundId} of {Amount} for Order {OrderId}: {Cause}", refund.Id, refund.Amount, order.Id, refund.Cause);
            try
            {
                await temporal.StartWorkflowAsync(
                    (RefundWorkflow wf) => wf.RunAsync(new RefundOrder(order.Id.Value, refund.Id.Value, attemptId.Value, refund.Amount.Value)),
                    new WorkflowOptions(RefundWorkflow.WorkflowId(refund.Id), OrderWorkflow.TaskQueue)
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
