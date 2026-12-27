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
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 120_000, stock: 10);
        var buyer = NewBuyer();

        await buyer.AddedToCartAsync(product.Variants[0].Id, 1);
        var cart = await buyer.AddedToCartAsync(product.Variants[0].Id, 2);

        var line = cart.Lines.ShouldHaveSingleItem();
        line.Quantity.ShouldBe(3);
        line.ProductName.ShouldBe(product.Name);
        line.ShopName.ShouldBe(shop.ShopName);
        line.LineTotal.ShouldBe(360_000);
        line.CoverImageUrl.ShouldBeNull();
        line.Availability.ShouldBeNull();
        line.Reason.ShouldBeNull();
        (cart.ItemsTotal, cart.ShippingTotal, cart.Total).ShouldBe((360_000, 30_000, 390_000));
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(3);
    }

    [Fact]
    public async Task Each_merchant_adds_one_shipping_fee()
    {
        var (first, _, _) = await app.NewMerchantAsync();
        var (second, _, _) = await app.NewMerchantAsync();
        var buyer = NewBuyer();

        await buyer.AddedToCartAsync((await first.PublishedAsync(1_000)).Variants[0].Id);
        await buyer.AddedToCartAsync((await first.PublishedAsync(2_000)).Variants[0].Id);
        var cart = await buyer.AddedToCartAsync((await second.PublishedAsync(3_000)).Variants[0].Id);

        cart.ShippingTotal.ShouldBe(60_000);
        cart.Total.ShouldBe(66_000);
    }

    [Fact]
    public async Task Quantity_can_be_changed_and_a_line_removed()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var variantId = (await merchant.PublishedAsync()).Variants[0].Id;
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(variantId);

        var changed = await buyer.PutAsJsonAsync($"/api/cart/lines/{variantId}", new { quantity = 7 }, Ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(7);

        (await buyer.DeleteAsync($"/api/cart/lines/{variantId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await buyer.CartAsync()).Lines.ShouldBeEmpty();
        (await buyer.DeleteAsync($"/api/cart/lines/{variantId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await buyer.PutAsJsonAsync($"/api/cart/lines/{variantId}", new { quantity = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_quantity_above_availability_is_marked_not_refused_and_left_out_of_the_total()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 2);

        var cart = await NewBuyer().AddedToCartAsync(product.Variants[0].Id, 3);

        var line = cart.Lines.ShouldHaveSingleItem();
        (line.Reason, line.Availability).ShouldBe(("NotEnoughAvailable", 2));
        cart.Total.ShouldBe(0);
    }

    [Fact]
    public async Task An_unpublished_product_stays_marked_and_clears_when_published_again()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync();
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);

        var unpublished = await merchant.PostAsJsonAsync($"/api/merchant/products/{product.Id}/unpublish", new { version = product.Version }, Ct);
        unpublished.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cart = await buyer.CartAsync();
        cart.Lines.ShouldHaveSingleItem().Reason.ShouldBe("Unavailable");
        cart.Total.ShouldBe(0);

        await merchant.PublishAsync((await unpublished.Content.ReadFromJsonAsync<MerchantProductDto>(Ct))!);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Reason.ShouldBeNull();
    }

    [Fact]
    public async Task A_merchant_owner_sees_its_own_variant_marked()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();

        var cart = await merchant.AddedToCartAsync((await merchant.PublishedAsync()).Variants[0].Id);

        cart.Lines.ShouldHaveSingleItem().Reason.ShouldBe("OwnMerchant");
        cart.Total.ShouldBe(0);
    }

    [Fact]
    public async Task A_variant_buyers_cannot_see_is_not_found()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var draft = await merchant.CreateSimpleProductAsync();
        var buyer = NewBuyer();

        (await buyer.AddToCartAsync(draft.Variants[0].Id)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await buyer.AddToCartAsync(Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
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
        var (merchant, _, _) = await app.NewMerchantAsync();
        var variantId = (await merchant.PublishedAsync()).Variants[0].Id;
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(variantId, 99);

        (await buyer.AddToCartAsync(variantId)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Racing_edits_never_lose_one_silently()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var variantId = (await merchant.PublishedAsync()).Variants[0].Id;
        var buyer = NewBuyer();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => buyer.AddToCartAsync(variantId)));

        var added = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        added.ShouldBeGreaterThan(0);
        responses.Where(r => r.StatusCode != HttpStatusCode.OK).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await buyer.CartAsync()).Lines.ShouldHaveSingleItem().Quantity.ShouldBe(added);
    }

    [Fact]
    public async Task A_buyer_never_sees_another_buyers_cart()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        await NewBuyer().AddedToCartAsync((await merchant.PublishedAsync()).Variants[0].Id);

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
