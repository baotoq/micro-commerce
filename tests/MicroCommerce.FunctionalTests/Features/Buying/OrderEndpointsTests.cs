using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>Placement, reading, cancellation and delivery against real PostgreSQL and Temporal servers.</summary>
public class OrderEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record OpenOrderProblem(string Type, Guid? OrderId);

    private HttpClient NewBuyer() => app.ClientFor(TestActor.Buyer());

    [Fact]
    public async Task Placing_holds_stock_and_empties_the_cart()
    {
        var admin = app.NewAdmin();
        var mug = await admin.PublishedAsync(100_000, stock: 5);
        var bowl = await admin.PublishedAsync(50_000, stock: 5);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(mug.Id, 2);
        await buyer.AddedToCartAsync(bowl.Id);

        var response = await buyer.PlaceAsync(280_000);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var order = (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!;
        response.Headers.Location!.ToString().ShouldBe($"/api/orders/{order.Id}");
        order.Status.ShouldBe("AwaitingPayment");
        order.DeliveryAddress.ShouldBe(BuyingHelpers.Delivery);
        (order.ItemsTotal, order.ShippingFee, order.Total).ShouldBe((250_000, 30_000, 280_000));
        (order.ExpiresAt - order.PlacedAt).ShouldBe(TimeSpan.FromMinutes(15));
        order.Lines.ShouldBe(
            [new OrderLineDto(mug.Id, mug.Name, 100_000, 2), new OrderLineDto(bowl.Id, bowl.Name, 50_000, 1)], ignoreOrder: true);

        (await buyer.CartAsync()).Lines.ShouldBeEmpty();
        (await buyer.AvailabilityAsync(mug)).ShouldBe(3);
        (await buyer.AvailabilityAsync(bowl)).ShouldBe(4);
        // An Admin sees what is on hand and how much of it is held.
        var held = await admin.ProductAsync(mug.Id);
        (held.Stock, held.Reserved).ShouldBe((5, 2));
    }

    [Fact]
    public async Task A_sold_out_product_is_listed_as_not_available()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 1);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id);
        (await buyer.BrowseAsync($"query={product.Name}")).Items.Single().Available.ShouldBeTrue();

        await buyer.PlacedAsync();

        (await buyer.BrowseAsync($"query={product.Name}")).Items.Single().Available.ShouldBeFalse();
    }

    [Fact]
    public async Task One_marked_line_refuses_the_whole_order()
    {
        var admin = app.NewAdmin();
        var fine = await admin.PublishedAsync(stock: 5);
        var scarce = await admin.PublishedAsync(stock: 1);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(fine.Id);
        var cart = await buyer.AddedToCartAsync(scarce.Id, 2);

        var response = await buyer.PlaceAsync(cart.Total);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe("cart-lines-not-buyable");
        (await response.LineProblemsAsync()).ShouldBe([new LineProblemDto(scarce.Id, "NotEnoughAvailable", 1)]);
        (await buyer.CartAsync()).Lines.Count.ShouldBe(2);
        (await buyer.AvailabilityAsync(fine)).ShouldBe(5);
    }

    [Fact]
    public async Task An_empty_cart_or_a_different_total_is_refused()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(price: 1_000, stock: 5);
        var buyer = NewBuyer();
        (await (await buyer.PlaceAsync(1)).ProblemAsync()).Type.ShouldBe("cart-empty");

        await buyer.AddedToCartAsync(product.Id);
        var response = await buyer.PlaceAsync(1_000);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe("order-total-changed");
        (await buyer.AvailabilityAsync(product)).ShouldBe(5);
    }

    [Fact]
    public async Task A_second_order_is_refused_while_one_awaits_payment()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id);
        var open = await buyer.PlacedAsync();
        var cart = await buyer.AddedToCartAsync(product.Id);

        var response = await buyer.PlaceAsync(cart.Total);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<OpenOrderProblem>(Ct)).ShouldBe(new OpenOrderProblem("order-open", open.Id));
        (await buyer.AvailabilityAsync(product)).ShouldBe(4);
    }

    [Fact]
    public async Task One_buyer_placing_many_times_at_once_gets_one_order_and_holds_stock_once()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 50);
        var buyer = NewBuyer();
        var cart = await buyer.AddedToCartAsync(product.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => buyer.PlaceAsync(cart.Total)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(7);
        // The losers' workflows give their stock back.
        await EventuallyAsync(async () => await buyer.AvailabilityAsync(product) == 49);
    }

    [Fact]
    public async Task A_hundred_buyers_racing_for_ten_units_place_exactly_ten_orders()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);
        var buyers = Enumerable.Range(0, 100).Select(_ => NewBuyer()).ToList();
        var carts = await Task.WhenAll(buyers.Select(b => b.AddedToCartAsync(product.Id)));

        var responses = await Task.WhenAll(buyers.Select(b => b.PlaceAsync(carts[0].Total)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(10);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(90);
        (await buyers[0].AvailabilityAsync(product)).ShouldBe(0);
    }

    [Fact]
    public async Task Orders_that_share_products_in_a_different_order_all_finish()
    {
        var admin = app.NewAdmin();
        var mug = await admin.PublishedAsync(stock: 40);
        var bowl = await admin.PublishedAsync(stock: 40);

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => ReserveAsync(
            OrderId.New(), i % 2 == 0 ? [mug, bowl] : [bowl, mug], 1, DateTimeOffset.UtcNow.AddMinutes(5)))).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        (await admin.AvailabilityAsync(mug)).ShouldBe(0);
        (await admin.AvailabilityAsync(bowl)).ShouldBe(0);
    }

    [Fact]
    public async Task An_admin_can_lower_stock_below_what_is_held_and_buyers_see_none_left()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        await ReserveAsync(OrderId.New(), product, 4, DateTimeOffset.UtcNow.AddMinutes(5));

        var edited = await admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product, stock: 2));

        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        var saved = (await edited.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        (saved.Stock, saved.Reserved).ShouldBe((2, 4));
        (await admin.AvailabilityAsync(product)).ShouldBe(0);
    }

    [Fact]
    public async Task Order_lines_keep_the_name_and_price_of_placement()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(price: 1_000);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id);
        var placed = await buyer.PlacedAsync();

        var edited = await admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product, name: "Renamed", price: 9_000));
        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));

        var line = (await buyer.GetFromJsonAsync<OrderDto>($"/api/orders/{placed.Id}", Ct))!.Lines.Single();
        (line.ProductName, line.UnitPrice).ShouldBe((product.Name, 1_000));
    }

    [Fact]
    public async Task When_the_payment_window_ends_the_order_is_cancelled_and_the_stock_returns()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 3);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id, 3);
        var order = await buyer.PlacedAsync();
        (await buyer.AvailabilityAsync(product)).ShouldBe(0);

        await EndPaymentWindowAsync(order.Id);

        (await buyer.GetFromJsonAsync<OrderDto>($"/api/orders/{order.Id}", Ct))!.Status.ShouldBe("Cancelled");
        (await buyer.AvailabilityAsync(product)).ShouldBe(3);

        // A repeated activity changes nothing, and the Buyer can try again.
        using (var scope = app.Services.CreateScope())
        {
            var activities = ActivatorUtilities.CreateInstance<OrderActivities>(scope.ServiceProvider);
            await activities.CancelOrderAsync(order.Id);
            await activities.ReleaseReservationsAsync(order.Id);
        }

        await buyer.AddedToCartAsync(product.Id);
        await buyer.PlacedAsync();
        (await buyer.AvailabilityAsync(product)).ShouldBe(2);
    }

    [Fact]
    public async Task A_workflow_without_a_saved_order_still_releases_the_stock()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 3);
        var id = OrderId.New();
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(20));
        (await admin.AvailabilityAsync(product)).ShouldBe(1);

        // What is left behind when the API stops right before it saves the Order.
        await app.Services.GetRequiredService<ITemporalClient>().ExecuteWorkflowAsync(
            (OrderWorkflow wf) => wf.RunAsync(new PlacedOrder(id.Value, Guid.NewGuid(), 1_000, DateTimeOffset.UtcNow.AddSeconds(1))),
            new WorkflowOptions(OrderWorkflow.WorkflowId(id), OrderWorkflow.TaskQueue));

        (await admin.AvailabilityAsync(product)).ShouldBe(3);
    }

    [Fact]
    public async Task A_reservation_past_its_deadline_stops_counting_and_a_repeat_reserves_once()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 3);

        await ReserveAsync(OrderId.New(), product, 3, DateTimeOffset.UtcNow.AddSeconds(-1));
        (await admin.AvailabilityAsync(product)).ShouldBe(3);

        var id = OrderId.New();
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(5));
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(5));
        (await admin.AvailabilityAsync(product)).ShouldBe(1);
    }

    [Fact]
    public async Task Orders_are_listed_newest_first_and_only_to_their_buyer()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id);
        var first = await buyer.PlacedAsync();
        await EndPaymentWindowAsync(first.Id);
        await buyer.AddedToCartAsync(product.Id);
        var second = await buyer.PlacedAsync();

        var page = (await buyer.GetFromJsonAsync<PageDto<OrderDto>>("/api/orders", Ct))!;
        page.Items.Select(c => c.Id).ShouldBe([second.Id, first.Id]);
        page.TotalCount.ShouldBe(2);
        (await buyer.GetFromJsonAsync<PageDto<OrderDto>>("/api/orders?page=2&pageSize=1", Ct))!.Items.Single().Id.ShouldBe(first.Id);

        var other = NewBuyer();
        (await other.GetFromJsonAsync<PageDto<OrderDto>>("/api/orders", Ct))!.Items.ShouldBeEmpty();
        (await other.GetAsync($"/api/orders/{first.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_invalid_address_names_each_field()
    {
        var response = await NewBuyer().PostAsJsonAsync("/api/orders",
            BuyingHelpers.OrderRequest(1_000, new DeliveryDto("", "abc", "", "", "Atlantis")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(
            ["deliveryAddress.recipientName", "deliveryAddress.phone", "deliveryAddress.street", "deliveryAddress.ward", "deliveryAddress.province"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Every_operation_needs_sign_in()
    {
        (await app.Client.PlaceAsync(1)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.GetAsync("/api/orders", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.GetAsync($"/api/orders/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>Ends the wait as the timer would, then waits for the workflow to finish.</summary>
    private async Task EndPaymentWindowAsync(Guid orderId)
    {
        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(orderId)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    private Task ReserveAsync(OrderId id, AdminProductDto product, int quantity, DateTimeOffset holdUntil) =>
        ReserveAsync(id, [product], quantity, holdUntil);

    private async Task ReserveAsync(OrderId id, AdminProductDto[] products, int quantity, DateTimeOffset holdUntil)
    {
        using var scope = app.Services.CreateScope();
        var shortfalls = await scope.ServiceProvider.GetRequiredService<IStockReservations>().ReserveAsync(
            id, products.ToDictionary(p => ProductId.From(p.Id), _ => quantity), holdUntil, Ct);
        shortfalls.ShouldBeEmpty();
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await condition()) await Task.Delay(100, timeout.Token);
    }
}
