using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>Placement, reading and expiry against real PostgreSQL and Temporal servers.</summary>
public class CheckoutEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record OpenCheckoutProblem(string Type, Guid? CheckoutId);

    private HttpClient NewBuyer() => app.ClientFor(TestActor.Buyer());

    [Fact]
    public async Task Placing_holds_stock_empties_the_cart_and_groups_by_merchant()
    {
        var (first, firstShop, _) = await app.NewMerchantAsync();
        var (second, secondShop, _) = await app.NewMerchantAsync();
        var mug = await first.PublishedAsync(100_000, stock: 5);
        var bowl = await second.PublishedAsync(50_000, stock: 5);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(mug.Variants[0].Id, 2);
        await buyer.AddedToCartAsync(bowl.Variants[0].Id);

        var response = await buyer.PlaceAsync(310_000);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var checkout = (await response.Content.ReadFromJsonAsync<CheckoutDto>(Ct))!;
        response.Headers.Location!.ToString().ShouldBe($"/api/checkouts/{checkout.Id}");
        checkout.Status.ShouldBe("AwaitingPayment");
        checkout.DeliveryAddress.ShouldBe(BuyingHelpers.Delivery);
        (checkout.ItemsTotal, checkout.ShippingTotal, checkout.Total).ShouldBe((250_000, 60_000, 310_000));
        (checkout.ExpiresAt - checkout.PlacedAt).ShouldBe(TimeSpan.FromMinutes(15));
        checkout.Merchants.Select(m => (m.MerchantId, m.Subtotal, m.ShippingFee))
            .ShouldBe([(firstShop.MerchantId, 200_000L, 30_000L), (secondShop.MerchantId, 50_000L, 30_000L)], ignoreOrder: true);

        (await buyer.CartAsync()).Lines.ShouldBeEmpty();
        (await buyer.AvailabilityAsync(mug)).ShouldBe(3);
        (await buyer.AvailabilityAsync(bowl)).ShouldBe(4);
        // The Merchant sees what is on hand and how much of it is held.
        var own = (await first.GetOwnProductAsync(mug.Id)).Variants[0];
        (own.Stock, own.Reserved).ShouldBe((5, 2));
    }

    [Fact]
    public async Task A_sold_out_product_is_listed_as_not_available()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 1);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        (await buyer.BrowseAsync($"shopId={shop.MerchantId}")).Items.Single().Available.ShouldBeTrue();

        await buyer.PlacedAsync();

        (await buyer.BrowseAsync($"shopId={shop.MerchantId}")).Items.Single().Available.ShouldBeFalse();
    }

    [Fact]
    public async Task One_marked_line_refuses_the_whole_checkout()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var fine = await merchant.PublishedAsync(stock: 5);
        var scarce = await merchant.PublishedAsync(stock: 1);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(fine.Variants[0].Id);
        var cart = await buyer.AddedToCartAsync(scarce.Variants[0].Id, 2);

        var response = await buyer.PlaceAsync(cart.Total);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe("cart-lines-not-buyable");
        (await response.LineProblemsAsync()).ShouldBe([new LineProblemDto(scarce.Variants[0].Id, "NotEnoughAvailable", 1)]);
        (await buyer.CartAsync()).Lines.Count.ShouldBe(2);
        (await buyer.AvailabilityAsync(fine)).ShouldBe(5);
    }

    [Fact]
    public async Task A_merchant_owner_cannot_buy_from_itself()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        await merchant.AddedToCartAsync((await merchant.PublishedAsync()).Variants[0].Id);

        var response = await merchant.PlaceAsync(150_000);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.LineProblemsAsync()).ShouldHaveSingleItem().Reason.ShouldBe("OwnMerchant");
    }

    [Fact]
    public async Task An_empty_cart_or_a_different_total_is_refused()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 1_000, stock: 5);
        var buyer = NewBuyer();
        (await (await buyer.PlaceAsync(1)).ProblemAsync()).Type.ShouldBe("cart-empty");

        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var response = await buyer.PlaceAsync(1_000);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe("checkout-total-changed");
        (await buyer.AvailabilityAsync(product)).ShouldBe(5);
    }

    [Fact]
    public async Task A_second_checkout_is_refused_while_one_awaits_payment()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 5);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var open = await buyer.PlacedAsync();
        var cart = await buyer.AddedToCartAsync(product.Variants[0].Id);

        var response = await buyer.PlaceAsync(cart.Total);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<OpenCheckoutProblem>(Ct)).ShouldBe(new OpenCheckoutProblem("checkout-open", open.Id));
        (await buyer.AvailabilityAsync(product)).ShouldBe(4);
    }

    [Fact]
    public async Task One_buyer_placing_many_times_at_once_gets_one_checkout_and_holds_stock_once()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 50);
        var buyer = NewBuyer();
        var cart = await buyer.AddedToCartAsync(product.Variants[0].Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => buyer.PlaceAsync(cart.Total)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(7);
        // The losers' workflows give their stock back.
        await EventuallyAsync(async () => await buyer.AvailabilityAsync(product) == 49);
    }

    [Fact]
    public async Task A_hundred_buyers_racing_for_ten_units_place_exactly_ten_checkouts()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 10);
        var buyers = Enumerable.Range(0, 100).Select(_ => NewBuyer()).ToList();
        var carts = await Task.WhenAll(buyers.Select(b => b.AddedToCartAsync(product.Variants[0].Id)));

        var responses = await Task.WhenAll(buyers.Select(b => b.PlaceAsync(carts[0].Total)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(10);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(90);
        (await buyers[0].AvailabilityAsync(product)).ShouldBe(0);
    }

    [Fact]
    public async Task Checkouts_that_share_variants_in_a_different_order_all_finish()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var mug = await merchant.PublishedAsync(stock: 40);
        var bowl = await merchant.PublishedAsync(stock: 40);

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => ReserveAsync(
            CheckoutId.New(), i % 2 == 0 ? [mug, bowl] : [bowl, mug], 1, DateTimeOffset.UtcNow.AddMinutes(5)))).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        (await merchant.AvailabilityAsync(mug)).ShouldBe(0);
        (await merchant.AvailabilityAsync(bowl)).ShouldBe(0);
    }

    [Fact]
    public async Task A_merchant_can_lower_stock_below_what_is_held_and_buyers_see_none_left()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 5);
        await ReserveAsync(CheckoutId.New(), product, 4, DateTimeOffset.UtcNow.AddMinutes(5));

        var edited = await merchant.PutAsJsonAsync($"/api/merchant/products/{product.Id}", new
        {
            name = product.Name,
            description = "",
            categoryId = product.CategoryId,
            options = Array.Empty<object>(),
            variants = new[] { ProductHelpers.VariantRequest(stock: 2) },
            version = product.Version,
        }, Ct);

        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        var variant = (await edited.Content.ReadFromJsonAsync<MerchantProductDto>(Ct))!.Variants.Single();
        (variant.Stock, variant.Reserved).ShouldBe((2, 4));
        (await merchant.AvailabilityAsync(product)).ShouldBe(0);
    }

    [Fact]
    public async Task Order_lines_keep_the_name_and_price_of_placement()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 1_000);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var placed = await buyer.PlacedAsync();

        var edited = await merchant.PutAsJsonAsync($"/api/merchant/products/{product.Id}", new
        {
            name = "Renamed",
            description = "",
            categoryId = product.CategoryId,
            options = Array.Empty<object>(),
            variants = new[] { ProductHelpers.VariantRequest(price: 9_000) },
            version = product.Version,
        }, Ct);
        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));

        var line = (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{placed.Id}", Ct))!.Merchants.Single().Lines.Single();
        (line.ProductName, line.UnitPrice).ShouldBe((product.Name, 1_000));
    }

    [Fact]
    public async Task When_the_payment_window_ends_the_checkout_expires_and_the_stock_returns()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 3);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id, 3);
        var checkout = await buyer.PlacedAsync();
        (await buyer.AvailabilityAsync(product)).ShouldBe(0);

        await EndPaymentWindowAsync(checkout.Id);

        (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{checkout.Id}", Ct))!.Status.ShouldBe("Expired");
        (await buyer.AvailabilityAsync(product)).ShouldBe(3);

        // A repeated activity changes nothing, and the Buyer can try again.
        using (var scope = app.Services.CreateScope())
        {
            var activities = ActivatorUtilities.CreateInstance<CheckoutActivities>(scope.ServiceProvider);
            await activities.ExpireCheckoutAsync(checkout.Id);
            await activities.ReleaseReservationsAsync(checkout.Id);
        }

        await buyer.AddedToCartAsync(product.Variants[0].Id);
        await buyer.PlacedAsync();
        (await buyer.AvailabilityAsync(product)).ShouldBe(2);
    }

    [Fact]
    public async Task A_workflow_without_a_saved_checkout_still_releases_the_stock()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 3);
        var id = CheckoutId.New();
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(20));
        (await merchant.AvailabilityAsync(product)).ShouldBe(1);

        // What is left behind when the API stops right before it saves the Checkout.
        await app.Services.GetRequiredService<ITemporalClient>().ExecuteWorkflowAsync(
            (CheckoutWorkflow wf) => wf.RunAsync(id.Value, DateTimeOffset.UtcNow.AddSeconds(1)),
            new WorkflowOptions(CheckoutWorkflow.WorkflowId(id), CheckoutWorkflow.TaskQueue));

        (await merchant.AvailabilityAsync(product)).ShouldBe(3);
    }

    [Fact]
    public async Task A_reservation_past_its_deadline_stops_counting_and_a_repeat_reserves_once()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 3);

        await ReserveAsync(CheckoutId.New(), product, 3, DateTimeOffset.UtcNow.AddSeconds(-1));
        (await merchant.AvailabilityAsync(product)).ShouldBe(3);

        var id = CheckoutId.New();
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(5));
        await ReserveAsync(id, product, 2, DateTimeOffset.UtcNow.AddMinutes(5));
        (await merchant.AvailabilityAsync(product)).ShouldBe(1);
    }

    [Fact]
    public async Task Checkouts_are_listed_newest_first_and_only_to_their_buyer()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 10);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var first = await buyer.PlacedAsync();
        await EndPaymentWindowAsync(first.Id);
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var second = await buyer.PlacedAsync();

        var page = (await buyer.GetFromJsonAsync<PageDto<CheckoutDto>>("/api/checkouts", Ct))!;
        page.Items.Select(c => c.Id).ShouldBe([second.Id, first.Id]);
        page.TotalCount.ShouldBe(2);
        (await buyer.GetFromJsonAsync<PageDto<CheckoutDto>>("/api/checkouts?page=2&pageSize=1", Ct))!.Items.Single().Id.ShouldBe(first.Id);

        var other = NewBuyer();
        (await other.GetFromJsonAsync<PageDto<CheckoutDto>>("/api/checkouts", Ct))!.Items.ShouldBeEmpty();
        (await other.GetAsync($"/api/checkouts/{first.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_invalid_address_names_each_field()
    {
        var response = await NewBuyer().PostAsJsonAsync("/api/checkouts",
            BuyingHelpers.CheckoutRequest(1_000, new DeliveryDto("", "abc", "", "", "Atlantis")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(
            ["deliveryAddress.recipientName", "deliveryAddress.phone", "deliveryAddress.street", "deliveryAddress.ward", "deliveryAddress.province"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Every_operation_needs_sign_in()
    {
        (await app.Client.PlaceAsync(1)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.GetAsync("/api/checkouts", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.GetAsync($"/api/checkouts/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>Ends the wait as the timer would, then waits for the workflow to finish.</summary>
    private async Task EndPaymentWindowAsync(Guid checkoutId)
    {
        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkoutId)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    private Task ReserveAsync(CheckoutId id, MerchantProductDto product, int quantity, DateTimeOffset holdUntil) =>
        ReserveAsync(id, [product], quantity, holdUntil);

    private async Task ReserveAsync(CheckoutId id, MerchantProductDto[] products, int quantity, DateTimeOffset holdUntil)
    {
        using var scope = app.Services.CreateScope();
        var shortfalls = await scope.ServiceProvider.GetRequiredService<IStockReservations>().ReserveAsync(
            id, AccountId.From(Guid.NewGuid()), products.ToDictionary(p => VariantId.From(p.Variants[0].Id), _ => new ReservationLine(quantity)), holdUntil, Ct);
        shortfalls.ShouldBeEmpty();
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await condition()) await Task.Delay(100, timeout.Token);
    }
}
