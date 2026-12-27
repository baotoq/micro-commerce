using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Buyer fills, changes and fixes a Cart (006).</summary>
[Trait("Journey", "Buyer")]
public class BuyerCartTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // 006 US1 #1, #2
    [Fact]
    public async Task A_buyer_picks_a_variant_and_adding_it_again_raises_its_quantity()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var mug = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Cart mug"), Ct,
            [new VariantInput(["Red"], 120_000, 20), new VariantInput(["Blue"], 150_000, 20)],
            [new OptionInput("Colour", ["Red", "Blue"])]);
        await SignInAsync(await Accounts.CreateAsync("buyer", Ct));
        await Page.GotoAsync($"/products/{mug.Id}");
        await Expect(Page.GetByText("120,000 · 20 available")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Blue" }).ClickAsync();
        await Expect(Page.GetByText("150,000 · 20 available")).ToBeVisibleAsync();
        await Page.GetByLabel("Quantity").FillAsync("2");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Cart (1)" })).ToBeVisibleAsync();
        await Page.GetByLabel("Quantity").FillAsync("3");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "View Cart" }).ClickAsync();

        await Expect(LineOf(mug)).ToHaveCountAsync(1);
        await Expect(LineOf(mug)).ToContainTextAsync("Blue");
        await Expect(LineOf(mug)).ToContainTextAsync("150,000 each");
        await Expect(QuantityOf(mug)).ToHaveValueAsync("5");
        await Expect(LineOf(mug)).ToContainTextAsync("750,000");
    }

    // 006 US1 #3, #5
    [Fact]
    public async Task A_buyer_sees_the_cart_grouped_by_shop_on_every_device()
    {
        var first = await Fixture.NewMerchantAsync(Ct);
        var second = await Fixture.NewMerchantAsync(Ct);
        var bowl = await Fixture.PublishedProductAsync(first.Token, TestRun.Unique("Cart bowl"), Ct, [new VariantInput([], 100_000, 5)]);
        var plate = await Fixture.PublishedProductAsync(second.Token, TestRun.Unique("Cart plate"), Ct, [new VariantInput([], 50_000, 5)]);
        var buyer = await BuyerWithAsync((bowl, 1), (plate, 2));

        await SignInAsync(buyer);
        var otherDevice = await NewSignedInContextAsync(buyer);

        foreach (var page in new[] { Page, otherDevice })
        {
            await page.GetByRole(AriaRole.Link, new() { Name = "Cart (2)" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = first.ShopName })).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = second.ShopName })).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = bowl.Name })).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = plate.Name })).ToBeVisibleAsync();

            // One Shipping Fee of 30,000 for each Merchant.
            await Expect(page.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["200,000", "60,000", "260,000"]);
        }
    }

    // 006 US2 #1, #2, #3
    [Fact]
    public async Task A_buyer_changes_a_quantity_within_1_to_99_and_removes_the_line()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var bowl = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Cart bowl"), Ct, [new VariantInput([], 100_000, 200)]);
        await SignInAsync(await BuyerWithAsync((bowl, 1)));
        await Page.GotoAsync("/cart");

        await SetQuantityAsync(bowl, "3");
        await Expect(LineOf(bowl)).ToContainTextAsync("300,000");
        await Expect(Page.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["300,000", "30,000", "330,000"]);

        foreach (var refused in new[] { "0", "100" })
        {
            await SetQuantityAsync(bowl, refused);
            await Expect(QuantityOf(bowl)).ToHaveValueAsync("3");
        }

        await Page.ReloadAsync();
        await Expect(QuantityOf(bowl)).ToHaveValueAsync("3");

        await Page.GetByRole(AriaRole.Button, new() { Name = $"Remove {bowl.Name}" }).ClickAsync();
        await Expect(Page.GetByText("Your Cart is empty.")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Cart (0)" })).ToBeVisibleAsync();
    }

    // 006 US3 #1, #3
    [Fact]
    public async Task A_buyer_cannot_check_out_an_unpublished_product_until_it_is_back()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var bowl = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Cart bowl"), Ct);
        await SignInAsync(await BuyerWithAsync((bowl, 1)));
        bowl = await Fixture.UnpublishAsync(merchant.Token, bowl, Ct);

        await Page.GotoAsync("/cart");
        await Expect(Page.GetByText("No longer available. Remove it to continue.")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Fix the marked lines to continue.")).ToBeVisibleAsync();
        await Expect(CheckoutLink()).ToHaveCountAsync(0);

        await Fixture.PublishAsync(merchant.Token, bowl, Ct);
        await Page.ReloadAsync();
        await Expect(LineOf(bowl)).ToBeVisibleAsync();
        await Expect(CheckoutLink()).ToBeVisibleAsync();
        await Expect(Page.GetByText("Fix the marked lines to continue.")).ToHaveCountAsync(0);
    }

    // 006 US3 #2, #4
    [Fact]
    public async Task A_buyer_sees_the_current_price_and_lowers_a_quantity_above_availability()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var bowl = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Cart bowl"), Ct, [new VariantInput([], 100_000, 5)]);
        await SignInAsync(await BuyerWithAsync((bowl, 3)));
        await Fixture.EditAsync(merchant.Token, bowl, bowl.Name, new VariantInput([], 90_000, 2), Ct);

        await Page.GotoAsync("/cart");
        await Expect(LineOf(bowl)).ToContainTextAsync("90,000 each");
        await Expect(LineOf(bowl)).ToContainTextAsync("Only 2 available.");
        await Expect(CheckoutLink()).ToHaveCountAsync(0);

        await SetQuantityAsync(bowl, "2");
        await Expect(CheckoutLink()).ToBeVisibleAsync();
        await Expect(LineOf(bowl)).Not.ToContainTextAsync("Only 2 available.");
    }

    // 006 US3 #5
    [Fact]
    public async Task A_merchant_cannot_buy_from_its_own_shop()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var bowl = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Cart bowl"), Ct);
        await Fixture.AddToCartAsync(merchant.Token, bowl, 1, Ct);

        await SignInAsync(merchant.Account);
        await Page.GotoAsync("/cart");

        await Expect(LineOf(bowl)).ToContainTextAsync("You can't buy from your own Shop.");
        await Expect(CheckoutLink()).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_visitor_is_asked_to_sign_in_to_see_a_cart()
    {
        await VisitAsync("/cart");

        await Expect(Page.GetByText("Sign in to see your Cart.")).ToBeVisibleAsync();
    }

    private async Task<TestAccount> BuyerWithAsync(params (CreatedProduct Product, int Quantity)[] lines)
    {
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var token = await Accounts.TokenAsync(buyer, Ct);
        foreach (var (product, quantity) in lines) await Fixture.AddToCartAsync(token, product, quantity, Ct);
        return buyer;
    }

    private ILocator LineOf(CreatedProduct product) => Page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = product.Name });

    private ILocator QuantityOf(CreatedProduct product) => Page.GetByLabel($"Quantity of {product.Name}");

    private ILocator CheckoutLink() => Page.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" });

    private async Task SetQuantityAsync(CreatedProduct product, string quantity)
    {
        await QuantityOf(product).FillAsync(quantity);
        await QuantityOf(product).PressAsync("Enter");
    }
}
