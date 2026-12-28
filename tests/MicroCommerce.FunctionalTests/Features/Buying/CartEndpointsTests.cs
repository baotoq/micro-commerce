using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Buying;

public class CartEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient NewBuyer() => app.ClientFor(TestActor.Buyer());

    [Fact]
    public async Task A_new_buyer_has_an_empty_cart()
    {
        var cart = await NewBuyer().CartAsync();

        cart.Lines.ShouldBeEmpty();
        cart.Total.ShouldBe(0);
    }

    [Fact]
    public async Task Adding_twice_sums_the_quantity_and_shows_live_details()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(price: 120_000, stock: 10);
        var buyer = NewBuyer();

        await buyer.AddedToCartAsync(product.Id, 1);
        var cart = await buyer.AddedToCartAsync(product.Id, 2);

        var line = cart.Lines.ShouldHaveSingleItem();
        line.Quantity.ShouldBe(3);
        line.ProductName.ShouldBe(product.Name);
        line.LineTotal.ShouldBe(360_000);
        line.CoverImageId.ShouldBeNull();
        line.Availability.ShouldBeNull();
        line.Reason.ShouldBeNull();
        (cart.ItemsTotal, cart.ShippingFee, cart.Total).ShouldBe((360_000, 30_000, 390_000));
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(3);
    }

    [Fact]
    public async Task The_shipping_fee_is_flat_however_many_products_there_are()
    {
        var admin = app.NewAdmin();
        var buyer = NewBuyer();

        await buyer.AddedToCartAsync((await admin.PublishedAsync(1_000)).Id);
        var cart = await buyer.AddedToCartAsync((await admin.PublishedAsync(2_000)).Id);

        (cart.ItemsTotal, cart.ShippingFee, cart.Total).ShouldBe((3_000, 30_000, 33_000));
    }

    [Fact]
    public async Task Quantity_can_be_changed_and_a_line_removed()
    {
        var admin = app.NewAdmin();
        var productId = (await admin.PublishedAsync()).Id;
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(productId);

        var changed = await buyer.PutAsJsonAsync($"/api/cart/lines/{productId}", new { quantity = 7 }, Ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(7);

        (await buyer.DeleteAsync($"/api/cart/lines/{productId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await buyer.CartAsync()).Lines.ShouldBeEmpty();
        (await buyer.DeleteAsync($"/api/cart/lines/{productId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await buyer.PutAsJsonAsync($"/api/cart/lines/{productId}", new { quantity = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_quantity_above_availability_is_marked_not_refused_and_left_out_of_the_total()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 2);

        var cart = await NewBuyer().AddedToCartAsync(product.Id, 3);

        var line = cart.Lines.ShouldHaveSingleItem();
        (line.Reason, line.Availability).ShouldBe(("NotEnoughAvailable", 2));
        cart.Total.ShouldBe(0);
    }

    [Fact]
    public async Task An_unpublished_product_stays_marked_and_clears_when_published_again()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync();
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Id);

        ApiFixture.Catalog.Unpublish(product.Id);
        var cart = await buyer.CartAsync();
        cart.Lines.ShouldHaveSingleItem().Reason.ShouldBe("Unavailable");
        cart.Total.ShouldBe(0);

        ApiFixture.Catalog.Publish(product.Id, product.Name, product.Price);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Reason.ShouldBeNull();
    }

    [Fact]
    public async Task A_product_buyers_cannot_see_is_not_found()
    {
        (await NewBuyer().AddToCartAsync(Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task While_catalog_is_away_the_cart_says_so_and_keeps_what_it_has()
    {
        var product = await app.NewAdmin().PublishedAsync();
        var buyer = NewBuyer();
        var cart = await buyer.AddedToCartAsync(product.Id);
        ApiFixture.Catalog.GoAwayFor(product.Id);

        HttpResponseMessage[] responses =
        [
            await buyer.GetAsync("/api/cart", Ct),
            await buyer.AddToCartAsync(product.Id),
            await buyer.PutAsJsonAsync($"/api/cart/lines/{product.Id}", new { quantity = 7 }, Ct),
            await buyer.PlaceAsync(cart.Total),
        ];

        foreach (var response in responses)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await response.ProblemAsync()).Type.ShouldBe("catalog-unavailable");
        }

        ApiFixture.Catalog.ComeBackFor(product.Id);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(1);
        (await buyer.AvailabilityAsync(product)).ShouldBe(product.Stock);
    }

    [Fact]
    public async Task A_product_that_nobody_counted_is_not_available()
    {
        var id = Guid.NewGuid();
        var cover = Guid.NewGuid();
        ApiFixture.Catalog.Publish(id, "Uncounted", 1_000, cover);

        var line = (await NewBuyer().AddedToCartAsync(id)).Lines.ShouldHaveSingleItem();

        (line.Reason, line.Availability, line.CoverImageId).ShouldBe(("NotEnoughAvailable", 0, cover));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task A_quantity_outside_1_to_99_is_a_validation_error(int quantity)
    {
        var response = await NewBuyer().AddToCartAsync(Guid.NewGuid(), quantity);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.ShouldContainKey("quantity");
    }

    [Fact]
    public async Task Adding_past_99_in_total_breaks_a_domain_rule()
    {
        var admin = app.NewAdmin();
        var productId = (await admin.PublishedAsync()).Id;
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(productId, 99);

        (await buyer.AddToCartAsync(productId)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Racing_edits_never_lose_one_silently()
    {
        var admin = app.NewAdmin();
        var productId = (await admin.PublishedAsync()).Id;
        var buyer = NewBuyer();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => buyer.AddToCartAsync(productId)));

        var added = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        added.ShouldBeGreaterThan(0);
        responses.Where(r => r.StatusCode != HttpStatusCode.OK).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(added);
    }

    [Fact]
    public async Task A_buyer_never_sees_another_buyers_cart()
    {
        var admin = app.NewAdmin();
        await NewBuyer().AddedToCartAsync((await admin.PublishedAsync()).Id);

        (await NewBuyer().CartAsync()).Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_operation_needs_sign_in()
    {
        var id = Guid.NewGuid();

        (await app.Client.GetAsync("/api/cart", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.AddToCartAsync(id)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.PutAsJsonAsync($"/api/cart/lines/{id}", new { quantity = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.DeleteAsync($"/api/cart/lines/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
