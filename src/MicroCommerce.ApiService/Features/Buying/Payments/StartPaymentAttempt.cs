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
/// Starts a Payment Attempt for the Buyer's own Order. The provider comes first: when it can't
/// be reached, the Order stays as it was. When saving fails instead, nobody ever learns the page's address.
/// </summary>
public sealed class StartPaymentAttemptEndpoint(
    ICurrentAccount currentAccount,
    BuyingDbContext db,
    IPaymentProvider provider,
    TimeProvider timeProvider,
    BuyingMetrics metrics,
    ILogger<StartPaymentAttemptEndpoint> logger) : Endpoint<GetOrderRequest, PaymentAttemptStarted>
{
    public override void Configure()
    {
        Post("/orders/{id}/payment-attempts");
        Summary(s =>
        {
            s.Summary = "Start paying one of the signed-in Buyer's Orders";
            s.Responses[201] = "The attempt was started; an earlier one in progress was abandoned.";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "No such Order among the Buyer's own.";
            s.Responses[409] = "order-paid or order-cancelled.";
            s.Responses[503] = "payment-unavailable: the payment provider can't be reached.";
        });
    }

    public override async Task HandleAsync(GetOrderRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var id = OrderId.From(req.Id);
        var attemptId = PaymentAttemptId.New();
        string? redirectUrl = null;
        for (var tries = 1; ; tries++)
        {
            var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == id && o.AccountId == account.Id, ct);
            if (order is null)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            if (!order.CanBePaid(timeProvider.GetUtcNow()))
            {
                await Send.ResultAsync(NotPayable(order));
                return;
            }

            try
            {
                redirectUrl ??= await provider.StartAsync(new PaymentRequest(attemptId, order.Total, $"/orders/{req.Id}"), ct);
            }
            catch (PaymentProviderUnavailableException e)
            {
                logger.LogWarning(e, "No Payment Attempt could be started for Order {OrderId}", id);
                await Send.ResultAsync(Problems.PaymentUnavailableResult());
                return;
            }

            // Asking the provider took time, so the payment window may have closed.
            var now = timeProvider.GetUtcNow();
            if (!order.CanBePaid(now)) continue;
            var before = OrderProgress.Of(order);
            order.StartAttempt(attemptId, now);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (tries < ReceiveConfirmationEndpoint.MaxTries)
            {
                db.ChangeTracker.Clear();
                continue;
            }

            metrics.Changed(before, order);
            logger.LogInformation("Payment Attempt {AttemptId} started for Order {OrderId}", attemptId, id);
            await Send.ResponseAsync(new PaymentAttemptStarted(attemptId.Value, redirectUrl), StatusCodes.Status201Created, ct);
            return;
        }
    }

    private static IResult NotPayable(MicroCommerce.Domain.Buying.Order order) =>
        Problems.Conflict(order.Status is OrderStatus.Paid or OrderStatus.Delivered ? Problems.OrderPaid : Problems.OrderCancelled);
}
