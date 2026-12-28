using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features;

/// <summary>The integration events that Notifications are made from (019 contracts/events.md), up to the message broker.</summary>
public class AnnouncementTests(ApiFixture app) : TestBase<ApiFixture>
{

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Started(Guid AttemptId);

    [Fact]
    public async Task A_paid_order_is_announced_once_to_its_buyer()
    {
        var (actor, buyer, order) = await PlacedAsync();

        await PayAsync(buyer, order.Id);

        var paid = await PublishedAsync<OrderPaidV1>(e => e.OrderId == order.Id);
        (paid.AccountId, paid.Total, paid.EventId).ShouldBe((Guid.Parse(actor.Subject), order.Total, $"order-paid:{order.Id}"));
        Published<OrderCancelledV1>().ShouldNotContain(e => e.OrderId == order.Id);
    }

    [Fact]
    public async Task An_expired_order_and_the_refund_of_its_late_payment_are_announced()
    {
        var (actor, buyer, order) = await PlacedAsync();
        var attempt = await StartAsync(buyer, order.Id);
        var workflow = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(order.Id)));

        await workflow.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        (await PublishedAsync<OrderCancelledV1>(e => e.OrderId == order.Id)).AccountId.ShouldBe(Guid.Parse(actor.Subject));
        await ApproveAsync(attempt);

        var refund = await PublishedAsync<RefundCompletedV1>(e => e.OrderId == order.Id);
        (refund.AccountId, refund.Amount).ShouldBe((Guid.Parse(actor.Subject), order.Total));
    }

    [Fact]
    public async Task A_delivered_order_is_announced_once_to_its_buyer()
    {
        var (actor, buyer, order) = await PlacedAsync();
        await PayAsync(buyer, order.Id);
        await PublishedAsync<OrderPaidV1>(e => e.OrderId == order.Id);
        var admin = app.NewAdmin();

        (await admin.PostAsync($"/api/admin/orders/{order.Id}/deliver", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var delivered = await PublishedAsync<OrderDeliveredV1>(e => e.OrderId == order.Id);
        (delivered.AccountId, delivered.EventId).ShouldBe((Guid.Parse(actor.Subject), $"order-delivered:{order.Id}"));

        // Asking again is allowed, and announces nothing more.
        (await admin.PostAsync($"/api/admin/orders/{order.Id}/deliver", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Published<OrderDeliveredV1>().Count(e => e.OrderId == order.Id).ShouldBe(1);
    }

    private async Task<(TestActor Actor, HttpClient Buyer, OrderDto Order)> PlacedAsync()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync();
        var actor = TestActor.Buyer();
        var buyer = app.ClientFor(actor);
        await buyer.AddedToCartAsync(product.Id);
        return (actor, buyer, await buyer.PlacedAsync());
    }

    private async Task PayAsync(HttpClient buyer, Guid orderId) => await ApproveAsync(await StartAsync(buyer, orderId));

    private static async Task<Guid> StartAsync(HttpClient buyer, Guid orderId)
    {
        var response = await buyer.PostAsync($"/api/orders/{orderId}/payment-attempts", null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Started>(Ct))!.AttemptId;
    }

    private async Task ApproveAsync(Guid attemptId) =>
        (await app.Client.PostAsJsonAsync($"/api/simulated-provider/payments/{attemptId}/decision", new { approve = true, delaySeconds = 0, times = 1 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

    private List<T> Published<T>() => [.. app.Publisher.ReceivedCalls().Select(c => c.GetArguments()[1]).OfType<T>()];

    private async Task<T> PublishedAsync<T>(Func<T, bool> match)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            var found = Published<T>().Where(match).ToList();
            if (found.Count > 0) return found[0];
            await Task.Delay(100, timeout.Token);
        }
    }
}
