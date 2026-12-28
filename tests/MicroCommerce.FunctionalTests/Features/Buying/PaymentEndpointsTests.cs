using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>What the shop does with what Payment tells it (042, 043). Payment's own tests cover paying itself.</summary>
public class PaymentEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Subscription(string Pubsubname, string Topic, string Route);

    [Fact]
    public async Task A_placed_order_can_be_paid_until_its_window_closes()
    {
        var (_, order, buyerId) = await PlacedAsync();

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (app.Payment.Opened(order.Id) is null)
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, "Payment never heard of the Order.");
            await Task.Delay(50, Ct);
        }

        app.Payment.Opened(order.Id).ShouldBe((buyerId, order.Total, order.ExpiresAt));
    }

    [Fact]
    public async Task A_payment_pays_the_order_once_and_takes_the_units_out_of_stock()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var (buyer, order, _) = await PlacedAsync(product, 2);
        var paidAt = app.Payment.Pay(order.Id)!.Value;

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.DeliverPaymentAsync(order.Id, paidAt)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        await EndedAsync(order.Id);
        var paid = await buyer.OrderAsync(order.Id);
        paid.Status.ShouldBe("Paid");
        paid.PaidAt!.Value.ShouldBe(paidAt, TimeSpan.FromMilliseconds(1));
        var current = await admin.ProductAsync(product.Id);
        (current.Stock, current.Reserved).ShouldBe((3, 0));
        app.Payment.Refunds.ShouldNotContain(order.Id);
    }

    [Fact]
    public async Task A_payment_whose_event_is_late_still_counts_when_the_window_closes()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 1);
        var (buyer, order, _) = await PlacedAsync(product);
        var paidAt = app.Payment.Pay(order.Id)!.Value;

        await CloseWindowAsync(order.Id);

        (await buyer.OrderAsync(order.Id)).Status.ShouldBe("Paid");
        (await buyer.AvailabilityAsync(product)).ShouldBe(0);
        (await app.DeliverPaymentAsync(order.Id, paidAt)).StatusCode.ShouldBe(HttpStatusCode.OK);
        app.Payment.Refunds.ShouldNotContain(order.Id);
    }

    [Fact]
    public async Task Money_for_a_cancelled_or_unknown_order_goes_back()
    {
        var (buyer, order, _) = await PlacedAsync();
        await CloseWindowAsync(order.Id);
        var unknown = Guid.NewGuid();

        (await app.DeliverPaymentAsync(order.Id, DateTimeOffset.UtcNow)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await app.DeliverPaymentAsync(unknown, DateTimeOffset.UtcNow)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var cancelled = await buyer.OrderAsync(order.Id);
        (cancelled.Status, cancelled.PaidAt).ShouldBe(("Cancelled", null));
        app.Payment.Refunds.ShouldContain(order.Id);
        app.Payment.Refunds.ShouldContain(unknown);
    }

    // Edge case: exactly one of the two wins, and the stock follows it.
    [Fact]
    public async Task Paying_and_cancelling_at_the_same_moment_has_one_outcome()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 20);
        var placed = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PlacedAsync(product)));

        var paid = await Task.WhenAll(placed.Select(async p =>
        {
            var closing = CloseWindowAsync(p.Order.Id);
            var paidAt = app.Payment.Pay(p.Order.Id);
            if (paidAt is not null) (await app.DeliverPaymentAsync(p.Order.Id, paidAt.Value)).StatusCode.ShouldBe(HttpStatusCode.OK);
            await closing;
            return paidAt is not null;
        }));

        var orders = await Task.WhenAll(placed.Select(p => p.Buyer.OrderAsync(p.Order.Id)));
        orders.Select(o => o.Status).ShouldBe(paid.Select(p => p ? "Paid" : "Cancelled"));
        app.Payment.Refunds.Intersect(orders.Select(o => o.Id)).ShouldBeEmpty();
        var current = await admin.ProductAsync(product.Id);
        (current.Stock, current.Reserved).ShouldBe((20 - paid.Count(p => p), 0));
    }

    [Fact]
    public async Task Only_the_sidecar_can_say_that_an_order_was_paid()
    {
        var (buyer, order, _) = await PlacedAsync();
        var paid = new { data = new { orderId = order.Id, paidAt = DateTimeOffset.UtcNow } };

        (await app.DeliverAsync(paid, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.DeliverAsync(paid, "guessed")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.GetAsync("/dapr/subscribe", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.DeliverAsync(new { data = (object?)null }, ApiFixture.DaprToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await app.DeliverAsync(new { data = new { } }, ApiFixture.DaprToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await buyer.OrderAsync(order.Id)).Status.ShouldBe("AwaitingPayment");
    }

    [Fact]
    public async Task The_sidecar_learns_what_the_shop_listens_to()
    {
        using var client = app.CreateClient(c => c.DefaultRequestHeaders.Add("dapr-api-token", ApiFixture.DaprToken));

        (await client.GetFromJsonAsync<List<Subscription>>("/dapr/subscribe", Ct))
            .ShouldBe([new Subscription("pubsub", "payment-succeeded", "/dapr/events/payment-succeeded")]);
    }

    private async Task<(HttpClient Buyer, OrderDto Order, Guid BuyerId)> PlacedAsync(AdminProductDto? product = null, int quantity = 1)
    {
        product ??= await app.NewAdmin().PublishedAsync();
        var actor = TestActor.Buyer();
        var buyer = app.ClientFor(actor);
        await buyer.AddedToCartAsync(product.Id, quantity);
        return (buyer, await buyer.PlacedAsync(), Guid.Parse(actor.Subject));
    }

    private WorkflowHandle<OrderWorkflow> WorkflowOf(Guid orderId) => app.Services.GetRequiredService<ITemporalClient>()
        .GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(orderId)));

    private Task EndedAsync(Guid orderId) => WorkflowOf(orderId).GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

    /// <summary>Ends the wait as the timer would, then waits for the workflow to finish.</summary>
    private async Task CloseWindowAsync(Guid orderId)
    {
        await WorkflowOf(orderId).SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await EndedAsync(orderId);
    }
}
