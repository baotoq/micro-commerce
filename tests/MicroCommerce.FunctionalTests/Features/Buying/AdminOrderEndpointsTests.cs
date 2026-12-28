using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>Admins see every Order and mark the Paid ones as Delivered (042).</summary>
public class AdminOrderEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Started(Guid AttemptId);

    [Fact]
    public async Task A_paid_order_is_delivered_once_and_the_buyer_sees_it()
    {
        var (buyer, order) = await PaidAsync();
        var admin = app.NewAdmin();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => DeliverAsync(admin, order.Id)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        var delivered = await buyer.OrderAsync(order.Id);
        delivered.Status.ShouldBe("Delivered");
        delivered.DeliveredAt.ShouldNotBeNull();

        (await DeliverAsync(admin, order.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await buyer.OrderAsync(order.Id)).DeliveredAt.ShouldBe(delivered.DeliveredAt);
    }

    [Fact]
    public async Task An_order_that_is_not_paid_cannot_be_delivered()
    {
        var (buyer, order) = await PlacedAsync();
        var admin = app.NewAdmin();

        var unpaid = await DeliverAsync(admin, order.Id);
        await CancelAsync(order.Id);
        var cancelled = await DeliverAsync(admin, order.Id);

        foreach (var response in new[] { unpaid, cancelled })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemAsync()).Type.ShouldBe("order-not-paid");
        }

        (await buyer.OrderAsync(order.Id)).Status.ShouldBe("Cancelled");
        (await DeliverAsync(admin, Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_list_spans_buyers_newest_first_and_filters_by_status()
    {
        var (_, waiting) = await PlacedAsync();
        var (_, paid) = await PaidAsync();
        var admin = app.NewAdmin();

        // Other tests place Orders at the same time.
        var all = await ListAsync(admin, "pageSize=100");
        all.Items.Select(o => o.PlacedAt).ShouldBeInOrder(SortDirection.Descending);
        all.Items.Select(o => o.Id).Where(id => id == waiting.Id || id == paid.Id).ShouldBe([paid.Id, waiting.Id]);

        var onlyPaid = await ListAsync(admin, "status=Paid&pageSize=100");
        onlyPaid.Items.ShouldAllBe(o => o.Status == "Paid");
        onlyPaid.Items.ShouldContain(o => o.Id == paid.Id);

        (await admin.GetAsync("/api/admin/orders?status=Lost", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.GetAsync("/api/admin/orders?page=0", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_admins_see_and_deliver_orders()
    {
        var (buyer, order) = await PaidAsync();

        foreach (var (client, expected) in new[] { (buyer, HttpStatusCode.Forbidden), (app.Client, HttpStatusCode.Unauthorized) })
        {
            (await client.GetAsync("/api/admin/orders", Ct)).StatusCode.ShouldBe(expected);
            (await DeliverAsync(client, order.Id)).StatusCode.ShouldBe(expected);
        }

        (await buyer.OrderAsync(order.Id)).Status.ShouldBe("Paid");
    }

    private async Task<(HttpClient Buyer, OrderDto Order)> PlacedAsync()
    {
        var product = await app.NewAdmin().PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Id);
        return (buyer, await buyer.PlacedAsync());
    }

    private async Task<(HttpClient Buyer, OrderDto Order)> PaidAsync()
    {
        var (buyer, order) = await PlacedAsync();
        var started = await buyer.PostAsync($"/api/orders/{order.Id}/payment-attempts", null, Ct);
        var attempt = (await started.Content.ReadFromJsonAsync<Started>(Ct))!.AttemptId;
        (await app.ConfirmAsync(new PaymentConfirmation(attempt, PaymentResult.Approved, order.Total))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return (buyer, order);
    }

    private static Task<HttpResponseMessage> DeliverAsync(HttpClient client, Guid orderId) =>
        client.PostAsync($"/api/admin/orders/{orderId}/deliver", null, Ct);

    private static async Task<PageDto<OrderDto>> ListAsync(HttpClient admin, string query) =>
        (await admin.GetFromJsonAsync<PageDto<OrderDto>>($"/api/admin/orders?{query}", Ct))!;

    private async Task CancelAsync(Guid orderId)
    {
        var handle = app.Services.GetRequiredService<ITemporalClient>().GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(orderId)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }
}
