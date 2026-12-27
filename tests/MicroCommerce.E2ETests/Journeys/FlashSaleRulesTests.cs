using System.Globalization;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>How a Flash Sale ends, limits an Account and is refused (022 User Story 3).</summary>
[Trait("Journey", "Merchant")]
public class FlashSaleRulesTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // 022 US3 #2 (sold out), #4
    [Fact]
    public async Task The_normal_price_returns_once_the_units_are_sold_and_the_buyer_keeps_the_lower_one()
    {
        var category = await Fixture.CreateCategoryAsync("Flash", Ct);
        var (merchant, mug) = await NewProductAsync(category.Id);
        await Fixture.ScheduleFlashSaleAsync(merchant.Token, mug, 60_000, units: 1, TimeSpan.FromHours(1), Ct);
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync("/");
        await visitor.GetByLabel("Category").SelectOptionAsync(category.Name);
        await Expect(visitor.GetByRole(AriaRole.Listitem).Filter(new() { HasText = mug.Name })).ToContainTextAsync("Flash Sale");
        await visitor.GetByRole(AriaRole.Link, new() { Name = mug.Name }).ClickAsync();
        await Expect(visitor.GetByText("60,000 · 10 available")).ToBeVisibleAsync();

        var (buyer, token) = await BuyerWithAsync(mug, 1);
        var checkoutId = (await Fixture.PlaceCheckoutAsync(token, Ct)).Id;

        await Expect(visitor.GetByText("100,000 · 9 available")).ToBeVisibleAsync();
        await Expect(visitor.GetByText("instead of")).ToHaveCountAsync(0);
        await SignInAsync(buyer);
        await Page.GotoAsync($"/checkouts/{checkoutId}");
        await Expect(Page.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["60,000", "30,000", "90,000"]);
    }

    // 022 US3 #2 (ended), #3
    [Fact]
    public async Task A_buyer_who_waits_until_the_flash_sale_ended_confirms_the_normal_price()
    {
        var (merchant, mug) = await NewProductAsync();
        var (buyer, _) = await BuyerWithAsync(mug, 1);
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{mug.Id}");
        await SignInAsync(buyer);

        // Long enough to open one page while it runs, on a busy machine too.
        await Fixture.ScheduleFlashSaleAsync(merchant.Token, mug, 60_000, units: 5, TimeSpan.FromSeconds(12), Ct);
        await Page.GotoAsync("/checkout");
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("90,000");
        await Expect(visitor.GetByText("60,000 · 10 available")).ToBeVisibleAsync();
        await Page.FillDeliveryAddressAsync();

        // The open Product page shows the end without a reload.
        await Expect(visitor.GetByText("100,000 · 10 available")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Page.PlaceCheckoutAsync();

        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("The total changed.");
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("130,000");
    }

    [Fact]
    public async Task A_buyer_cannot_take_more_than_the_limit_per_account()
    {
        var (merchant, mug) = await NewProductAsync();
        await Fixture.ScheduleFlashSaleAsync(merchant.Token, mug, 60_000, units: 5, TimeSpan.FromHours(1), Ct, limitPerAccount: 1);
        var (buyer, _) = await BuyerWithAsync(mug, 2);
        await SignInAsync(buyer);

        await Page.GotoAsync("/cart");
        await Expect(Page.GetByText("Only 1 for you at the Flash Sale price.")).ToBeVisibleAsync();
        await Page.GetByLabel($"Quantity of {mug.Name}").FillAsync("1");
        await Page.GetByLabel($"Quantity of {mug.Name}").PressAsync("Enter");

        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("90,000");
    }

    [Fact]
    public async Task A_merchant_schedules_a_later_flash_sale_but_not_two_at_once_or_above_the_normal_price()
    {
        var (merchant, mug) = await NewProductAsync();
        await SignInAsync(merchant.Account);
        await Page.GotoAsync("/merchant/flash-sales");
        await Expect(Page.GetByText("You have no Flash Sales yet.")).ToBeVisibleAsync();

        // The normal price is 100,000, so the browser refuses it as a Flash Sale price.
        await FillFlashSaleAsync(mug, "100000");
        await ScheduleAsync();
        await Expect(Page.GetByLabel("Default Flash Sale price")).ToHaveJSPropertyAsync("validity.rangeOverflow", true);

        await Page.GetByLabel("Default Flash Sale price").FillAsync("60000");
        await ScheduleAsync();
        await Expect(Page.GetByText("Scheduled", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByText("0 of 5 sold")).ToHaveCountAsync(1);

        await FillFlashSaleAsync(mug, "50000");
        await ScheduleAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("A Variant is already in another Flash Sale at that time.");
        await Expect(Page.GetByText("0 of 5 sold")).ToHaveCountAsync(1);

        // It hasn't started, so Buyers still see the normal price.
        await Page.GotoAsync($"/products/{mug.Id}");
        await Expect(Page.GetByText("100,000 · 10 available")).ToBeVisibleAsync();
    }

    private async Task FillFlashSaleAsync(CreatedProduct product, string price)
    {
        await Page.GetByLabel("Product").SelectOptionAsync(product.Name);
        await Page.GetByLabel("Starts").FillAsync(LocalTime(DateTime.Now.AddDays(1)));
        await Page.GetByLabel("Ends").FillAsync(LocalTime(DateTime.Now.AddDays(2)));
        await Page.GetByLabel("Default Flash Sale price").FillAsync(price);
        await Page.GetByLabel("Default units").FillAsync("5");
    }

    private Task ScheduleAsync() => Page.GetByRole(AriaRole.Button, new() { Name = "Schedule Flash Sale" }).ClickAsync();

    private static string LocalTime(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private async Task<(SellingAccount Merchant, CreatedProduct Product)> NewProductAsync(Guid? categoryId = null)
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        return (merchant, await Fixture.PublishedProductAsync(
            merchant.Token, TestRun.Unique("Flash mug"), Ct, [new VariantInput([], 100_000, 10)], categoryId: categoryId));
    }

    private async Task<(TestAccount Buyer, string Token)> BuyerWithAsync(CreatedProduct product, int quantity)
    {
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var token = await Accounts.TokenAsync(buyer, Ct);
        await Fixture.AddToCartAsync(token, product, quantity, Ct);
        return (buyer, token);
    }
}
