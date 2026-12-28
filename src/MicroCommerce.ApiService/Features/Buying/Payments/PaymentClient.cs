using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using MicroCommerce.Contracts.Payment.V1;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <summary>Where Payment is, and what proves to it that a call comes from here.</summary>
public sealed class PaymentOptions
{
    public const string Section = "Payment";

    public string Address { get; set; } = "http://localhost:5456";

    public string Token { get; set; } = "";
}

/// <summary>What an Order needs of Payment (043). Each call can be repeated: the second one changes nothing more.</summary>
public interface IPaymentClient
{
    /// <summary>Lets the Order's Buyer pay it until the deadline.</summary>
    Task OpenAsync(OrderId orderId, AccountId accountId, Money amount, DateTimeOffset deadline, CancellationToken ct);

    /// <summary>
    /// Keeps the Order from being paid from now on, and returns null. When it was paid already, returns when instead.
    /// </summary>
    Task<DateTimeOffset?> CloseAsync(OrderId orderId, CancellationToken ct);

    /// <summary>Returns the money of an Order that was paid, but can't be any more.</summary>
    Task RefundAsync(OrderId orderId, CancellationToken ct);
}

public sealed class GrpcPaymentClient(PaymentService.PaymentServiceClient payment) : IPaymentClient
{
    public async Task OpenAsync(OrderId orderId, AccountId accountId, Money amount, DateTimeOffset deadline, CancellationToken ct) =>
        await payment.OpenPaymentAsync(new OpenPaymentRequest
        {
            OrderId = orderId.Value.ToString(),
            AccountId = accountId.Value.ToString(),
            Amount = amount.Value,
            Deadline = deadline.ToTimestamp(),
        }, cancellationToken: ct);

    public async Task<DateTimeOffset?> CloseAsync(OrderId orderId, CancellationToken ct)
    {
        try
        {
            var closed = await payment.ClosePaymentAsync(new ClosePaymentRequest { OrderId = orderId.Value.ToString() }, cancellationToken: ct);
            return closed.PaidAt?.ToDateTimeOffset();
        }
        catch (RpcException e) when (e.StatusCode == StatusCode.NotFound)
        {
            // Payment was away until now, so nobody could pay.
            return null;
        }
    }

    public async Task RefundAsync(OrderId orderId, CancellationToken ct) =>
        await payment.RefundPaymentAsync(new RefundPaymentRequest { OrderId = orderId.Value.ToString() }, cancellationToken: ct);
}
