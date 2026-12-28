using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.Contracts.Payment.V1;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Features.Buying;

/// <summary>What the answers of Payment mean for an Order whose payment window closed.</summary>
public class GrpcPaymentClientTests
{
    private static readonly DateTimeOffset PaidAt = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private readonly PaymentService.PaymentServiceClient _payment = Substitute.For<PaymentService.PaymentServiceClient>();

    [Fact]
    public async Task A_paid_order_says_when() =>
        (await CloseAsync(Task.FromResult(new ClosePaymentResponse { PaidAt = PaidAt.ToTimestamp() }))).ShouldBe(PaidAt);

    [Fact]
    public async Task A_closed_order_was_not_paid() => (await CloseAsync(Task.FromResult(new ClosePaymentResponse()))).ShouldBeNull();

    [Fact]
    public async Task An_order_that_payment_never_heard_of_was_not_paid() => (await CloseAsync(Failed(StatusCode.NotFound))).ShouldBeNull();

    [Fact]
    public async Task Any_other_failure_says_nothing_about_the_money() =>
        (await Should.ThrowAsync<RpcException>(() => CloseAsync(Failed(StatusCode.Unavailable)))).StatusCode.ShouldBe(StatusCode.Unavailable);

    private static Task<ClosePaymentResponse> Failed(StatusCode code) =>
        Task.FromException<ClosePaymentResponse>(new RpcException(new Status(code, "")));

    private Task<DateTimeOffset?> CloseAsync(Task<ClosePaymentResponse> answer)
    {
        _payment.ClosePaymentAsync(Arg.Any<ClosePaymentRequest>(), cancellationToken: Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new AsyncUnaryCall<ClosePaymentResponse>(answer, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        return new GrpcPaymentClient(_payment).CloseAsync(OrderId.New(), TestContext.Current.CancellationToken);
    }
}
