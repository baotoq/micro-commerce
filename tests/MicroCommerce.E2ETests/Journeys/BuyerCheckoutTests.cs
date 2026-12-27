using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Buyer fills a Cart and places a Checkout that holds the stock (006 and 008, User Story 1).</summary>
[Trait("Journey", "Buyer")]
public class BuyerCheckoutTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task A_buyer_adds_a_product_to_the_cart_and_places_a_checkout()
    {
        var merchant = await Accounts.TokenAsync(await Accounts.CreateAsync("merchant", Ct), Ct);
        var shop = await Fixture.OpenMerchantAsync(merchant, Ct);
        var mug = await Fixture.PublishAsync(merchant,
            await Fixture.CreateProductAsync(merchant, TestRun.Unique("Checkout mug"), null, [new VariantInput([], 120_000, 2)], Ct), Ct);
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
        await Page.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();

        await Expect(Page.GetByText("Awaiting Payment")).ToBeVisibleAsync();
        await Expect(Page.GetByText(new Regex("expires in 1[45]:"))).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = shop.ShopName })).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Link, new() { Name = "Cart (0)" }).ClickAsync();
        await Expect(Page.GetByText("Your Cart is empty.")).ToBeVisibleAsync();

        // The stock is held, so another visitor can't buy it.
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{mug.Id}");
        await Expect(visitor.GetByText("Sold out")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_visitor_who_signs_in_to_buy_comes_back_to_the_product()
    {
        var merchant = await Accounts.TokenAsync(await Accounts.CreateAsync("merchant", Ct), Ct);
        await Fixture.OpenMerchantAsync(merchant, Ct);
        var mug = await Fixture.PublishAsync(merchant,
            await Fixture.CreateProductAsync(merchant, TestRun.Unique("Return mug"), null, [new VariantInput([], 120_000, 2)], Ct), Ct);

        await SignInFromAsync($"/products/{mug.Id}", "Sign in to buy", await Accounts.CreateAsync("buyer", Ct));

        await Expect(Page).ToHaveURLAsync(new Regex($"/products/{mug.Id}$", RegexOptions.None, TimeSpan.FromSeconds(1)));
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = mug.Name })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" })).ToBeEnabledAsync();
    }
}
