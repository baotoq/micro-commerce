using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <summary>What Payment says once an Order's money arrived in full and in time. Only the fields that are used here.</summary>
public sealed record PaymentSucceeded(Guid OrderId, DateTimeOffset PaidAt)
{
    public const string Topic = "payment-succeeded";
}

/// <summary>A Dapr CloudEvent envelope; only its data matters here.</summary>
public sealed record PaymentSucceededCloudEvent(PaymentSucceeded? Data);

public sealed class PaymentSucceededCloudEventValidator : Validator<PaymentSucceededCloudEvent>
{
    public PaymentSucceededCloudEventValidator()
    {
        RuleFor(x => x.Data).NotNull().WithMessage("data is required.");
        When(x => x.Data is not null, () =>
        {
            RuleFor(x => x.Data!.OrderId).NotEmpty().WithMessage("data.orderId is required.");
            RuleFor(x => x.Data!.PaidAt).NotEmpty().WithMessage("data.paidAt is required.");
        });
    }
}

/// <summary>
/// Marks the Order as Paid and lets its workflow go on. An event can arrive twice, and after the Order was cancelled: then
/// its money goes back. A failure answers 500, and Dapr delivers the event again.
/// </summary>
public sealed class PaymentSucceededSubscriber(
    BuyingDbContext db, IPaymentClient payments, ITemporalClient temporal, BuyingMetrics metrics, ILogger<PaymentSucceededSubscriber> logger)
    : Endpoint<PaymentSucceededCloudEvent>
{
    public const string Route = "/dapr/events/payment-succeeded";

    public override void Configure()
    {
        Post(Route);
        RoutePrefixOverride(string.Empty);
        AuthSchemes(DaprSubscribeEndpoint.AuthScheme);
        Options(x => x.ExcludeFromDescription());
    }

    public override async Task HandleAsync(PaymentSucceededCloudEvent req, CancellationToken ct)
    {
        var id = OrderId.From(req.Data!.OrderId);
        if (await PayAsync(id, req.Data.PaidAt, ct))
        {
            await TellWorkflowAsync(id, ct);
        }
        else
        {
            logger.LogWarning("Order {OrderId} was paid but can't be any more, so its money goes back", id);
            await payments.RefundAsync(id, ct);
        }

        await Send.OkAsync(cancellation: ct);
    }

    /// <summary>Returns false when the Order is Cancelled, or was never saved.</summary>
    private async Task<bool> PayAsync(OrderId id, DateTimeOffset paidAt, CancellationToken ct)
    {
        const int maxTries = 5;
        var tries = 0;
        while (true)
        {
            var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == id, ct);
            if (order is null) return false;

            var before = order.Status;
            var paid = order.Pay(paidAt);
            try
            {
                await db.SaveChangesAsync(ct);
                metrics.Changed(before, order);
                return paid;
            }
            catch (DbUpdateConcurrencyException) when (++tries < maxTries)
            {
                // It was cancelled at the same moment. Decide again from what is there now.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task TellWorkflowAsync(OrderId id, CancellationToken ct)
    {
        try
        {
            await temporal.GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(id)).SignalAsync(
                wf => wf.PaidAsync(), new() { Rpc = new RpcOptions { CancellationToken = ct, Timeout = TimeSpan.FromSeconds(10) } });
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            // It already dealt with the payment and ended.
        }
    }
}
