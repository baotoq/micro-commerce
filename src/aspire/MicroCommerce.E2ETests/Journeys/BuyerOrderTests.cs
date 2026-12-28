using System.Text.RegularExpressions;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Buyer fills a Cart and places an Order that holds the stock (006 and 008, User Story 1).</summary>
[Trait("Journey", "Buyer")]
public class BuyerOrderTests(ShopFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task A_buyer_adds_a_product_to_the_cart_and_places_an_order()
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Checkout mug"), Ct, 120_000, stock: 2);
        await SignInAsync(await Accounts.CreateAsync("buyer", Ct));

        await Page.GotoAsync($"/products/{mug.Id}");
        await Page.GetByLabel("Quantity").FillAsync("2");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Cart (1)" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "View Cart" }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = mug.Name })).ToBeVisibleAsync();
        await Expect(Page.GetByText("270,000")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" }).ClickAsync();

        await Page.GetByLabel("Recipient name").FillAsync("Bea Buyer");
        await Page.GetByLabel("Phone").FillAsync("0901234567");
        await Page.GetByLabel("Street").FillAsync("12 Lê Lợi");
        await Page.GetByLabel("Ward").FillAsync("Bến Thành");
        await Page.GetByLabel("Province").SelectOptionAsync("Hồ Chí Minh");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Place Order" }).ClickAsync();

        await Expect(Page.GetByText("Awaiting Payment")).ToBeVisibleAsync();
        await Expect(Page.GetByText(new Regex("time left to pay: 1[45]:", RegexOptions.None, TimeSpan.FromSeconds(1)))).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Link, new() { Name = "Cart (0)" }).ClickAsync();
        await Expect(Page.GetByText("Your Cart is empty.")).ToBeVisibleAsync();

        // The stock is held, so another visitor can't buy it.
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{mug.Id}");
        await Expect(visitor.GetByRole(AriaRole.Article).GetByText("Sold out")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_visitor_who_signs_in_to_buy_comes_back_to_the_product()
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Return mug"), Ct, 120_000, stock: 2);

        await SignInFromAsync($"/products/{mug.Id}", "Sign in to buy", await Accounts.CreateAsync("buyer", Ct));

        await Expect(Page).ToHaveURLAsync(new Regex($"/products/{mug.Id}$", RegexOptions.None, TimeSpan.FromSeconds(1)));
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = mug.Name })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" })).ToBeEnabledAsync();
    }

    [Fact]
    public async Task A_buyer_who_signs_in_from_a_link_to_an_order_comes_back_to_that_order()
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Linked mug"), Ct, 120_000, stock: 1);
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var order = await Fixture.PlaceOrderAsync(await Accounts.TokenAsync(buyer, Ct), mug, 1, Ct);

        await SignInFromAsync($"/orders/{order.Id}", "Sign in", buyer);

        await Expect(Page).ToHaveURLAsync($"/orders/{order.Id}");
        await Expect(Page.GetByText(mug.Name)).ToBeVisibleAsync();
    }
}
