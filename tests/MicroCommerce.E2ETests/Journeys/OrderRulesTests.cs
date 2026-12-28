using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>What a placed Order keeps, when placing one is refused, and how it is cancelled (008).</summary>
[Trait("Journey", "Buyer")]
public class OrderRulesTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // 008 US1 #1, #2
    [Fact]
    public async Task An_order_keeps_the_names_and_prices_it_was_placed_with()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var plate = await NewProductAsync("Ordered plate", 50_000);
        var (buyer, token) = await BuyerWithAsync(bowl, plate);
        var orderId = (await Fixture.PlaceOrderAsync(token, Ct)).Id;

        var newName = TestRun.Unique("Renamed bowl");
        await Fixture.EditAsync(bowl, newName, 999_000, 5, Ct);
        await SignInAsync(buyer);
        await Page.GotoAsync($"/orders/{orderId}");

        await Expect(Page.GetByText($"1 × {bowl.Name}")).ToBeVisibleAsync();
        await Expect(Page.GetByText($"1 × {plate.Name}")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["150,000", "30,000", "180,000"]);
        await Expect(Page.GetByText("12 Lê Lợi, Bến Thành, Hồ Chí Minh")).ToBeVisibleAsync();
        await Expect(Page.GetByText(newName)).ToHaveCountAsync(0);
    }

    // 008 US1 #3
    [Fact]
    public async Task A_buyer_sees_which_part_of_the_delivery_address_is_wrong_and_nothing_is_placed()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var (buyer, _) = await BuyerWithAsync(bowl);
        await SignInAsync(buyer);
        await Page.GotoAsync("/checkout");
        await Page.FillDeliveryAddressAsync();

        // The browser itself stops a missing part; the API judges the rest.
        await Page.GetByLabel("Province").SelectOptionAsync("");
        await Page.PlaceOrderAsync();
        await Expect(Page.GetByLabel("Province")).ToHaveJSPropertyAsync("validity.valueMissing", true);
        await Page.GetByLabel("Province").SelectOptionAsync("Hà Nội");
        await Page.GetByLabel("Phone").FillAsync("not a phone");
        await Page.PlaceOrderAsync();
        await Expect(Page.GetByText("phone must be a valid phone number.")).ToBeVisibleAsync();

        await Page.GotoAsync("/orders");
        await Expect(Page.GetByText("You haven't placed an Order yet.")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Cart (1)" })).ToBeVisibleAsync();
    }

    // 008 US2 #1
    [Fact]
    public async Task An_order_with_one_line_that_cannot_be_bought_is_refused_as_a_whole()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var plate = await NewProductAsync("Ordered plate", 50_000);
        var (buyer, _) = await BuyerWithAsync(bowl, plate);
        await SignInAsync(buyer);
        await Page.GotoAsync("/checkout");
        await Page.FillDeliveryAddressAsync();
        await Fixture.UnpublishAsync(plate, Ct);

        await Page.PlaceOrderAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Some Cart lines can't be bought.");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Review your Cart" }).ClickAsync();

        await Expect(Page.GetByText("No longer available. Remove it to continue.")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = bowl.Name })).ToBeVisibleAsync();
        await Page.GotoAsync("/orders");
        await Expect(Page.GetByText("You haven't placed an Order yet.")).ToBeVisibleAsync();
    }

    // 008 US2 #2
    [Fact]
    public async Task A_buyer_confirms_the_new_total_after_a_price_changed()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var (buyer, _) = await BuyerWithAsync(bowl);
        await SignInAsync(buyer);
        await Page.GotoAsync("/checkout");
        await Page.FillDeliveryAddressAsync();
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("130,000");
        await Fixture.EditAsync(bowl, bowl.Name, 110_000, 5, Ct);

        await Page.PlaceOrderAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("The total changed.");
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("140,000");

        await Page.PlaceOrderAsync();
        await Expect(Page.GetByText("Awaiting Payment")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Definition).Last).ToHaveTextAsync("140,000");
    }

    // 008 US2 #3
    [Fact]
    public async Task Only_one_of_two_buyers_gets_the_last_unit()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000, stock: 1);
        var pages = new List<IPage>();
        for (var i = 0; i < 2; i++)
        {
            var (buyer, _) = await BuyerWithAsync(bowl);
            var page = await NewSignedInContextAsync(buyer);
            await page.GotoAsync("/checkout");
            await page.FillDeliveryAddressAsync();
            pages.Add(page);
        }

        await Task.WhenAll(pages.Select(p => p.PlaceOrderAsync()));

        var placed = 0;
        foreach (var page in pages)
        {
            var success = page.GetByText("Awaiting Payment");
            var refusal = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Some Cart lines can't be bought." });
            await Expect(success.Or(refusal)).ToBeVisibleAsync();
            placed += await success.CountAsync();
        }

        placed.ShouldBe(1);
    }

    // 008 US2 #4, US4 #1
    [Fact]
    public async Task A_buyer_with_an_open_order_is_led_to_it_instead_of_placing_another()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var (buyer, token) = await BuyerWithAsync(bowl);
        await Fixture.PlaceOrderAsync(token, Ct);
        await Fixture.AddToCartAsync(token, bowl, 1, Ct);
        await SignInAsync(buyer);
        await Page.GotoAsync("/checkout");
        await Page.FillDeliveryAddressAsync();

        await Page.PlaceOrderAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("This Account already has an Order awaiting payment.");
        await Page.GetByRole(AriaRole.Link, new() { Name = "See the open Order" }).ClickAsync();

        var open = Page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Awaiting Payment" });
        await Expect(open).ToHaveCountAsync(1);
        await Expect(open).ToContainTextAsync("130,000");
        await Expect(open).ToContainTextAsync(new Regex(@"1[45]:\d\d left to pay", RegexOptions.None, TimeSpan.FromSeconds(1)));
        await open.GetByRole(AriaRole.Link).ClickAsync();
        await Expect(Page.GetByText($"1 × {bowl.Name}")).ToBeVisibleAsync();
    }

    // 008 US4 #2
    [Fact]
    public async Task A_buyer_cannot_open_another_accounts_order()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000);
        var (_, token) = await BuyerWithAsync(bowl);
        var orderId = (await Fixture.PlaceOrderAsync(token, Ct)).Id;

        await SignInAsync(await Accounts.CreateAsync("buyer", Ct));
        await Page.GotoAsync($"/orders/{orderId}");

        await Expect(Page.GetByText("Order not found.")).ToBeVisibleAsync();
        await Expect(Page.GetByText(bowl.Name)).ToHaveCountAsync(0);
    }

    // 008 US3 #1, #3
    [Fact]
    public async Task An_unpaid_order_is_cancelled_and_its_stock_can_be_bought_again()
    {
        var bowl = await NewProductAsync("Ordered bowl", 100_000, stock: 1);
        var (buyer, token) = await BuyerWithAsync(bowl);
        var orderId = (await Fixture.PlaceOrderAsync(token, Ct)).Id;
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{bowl.Id}");
        await Expect(visitor.GetByText("100,000 · Sold out")).ToBeVisibleAsync();
        await SignInAsync(buyer);
        await Page.GotoAsync($"/orders/{orderId}");
        await Expect(Page.GetByText("Awaiting Payment")).ToBeVisibleAsync();

        await Fixture.EndPaymentWindowAsync(orderId, Ct);

        // The page reads the Order again at its deadline, which is still minutes away here.
        await EventuallyAsync(
            () => Page.ReloadAsync(),
            () => Expect(Page.GetByText("It wasn't paid in time, so its stock was released.")).ToBeVisibleAsync(new() { Timeout = 1_000 }));
        await Expect(Page.GetByText("Cancelled", new() { Exact = true })).ToBeVisibleAsync();

        await visitor.ReloadAsync();
        await Expect(visitor.GetByText("100,000 · 1 available")).ToBeVisibleAsync();
    }

    private Task<CreatedProduct> NewProductAsync(string prefix, long price, int stock = 5) =>
        Fixture.PublishedProductAsync(TestRun.Unique(prefix), Ct, price, stock);

    /// <summary>A Buyer with one unit of each Product in its Cart.</summary>
    private async Task<(TestAccount Buyer, string Token)> BuyerWithAsync(params CreatedProduct[] products)
    {
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var token = await Accounts.TokenAsync(buyer, Ct);
        foreach (var product in products) await Fixture.AddToCartAsync(token, product, 1, Ct);
        return (buyer, token);
    }
}
