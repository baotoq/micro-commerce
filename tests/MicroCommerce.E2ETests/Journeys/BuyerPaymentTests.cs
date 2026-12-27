using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.BuyingArrange;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Buyer pays a Checkout at the simulated provider, and money too much comes back (009).</summary>
[Trait("Journey", "Buyer")]
public class BuyerPaymentTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    private static readonly Regex ProviderPage = new("/simulated-provider/", RegexOptions.None, TimeSpan.FromSeconds(1));

    private static Regex CheckoutPage(Guid id) => new($"/checkouts/{id}$", RegexOptions.None, TimeSpan.FromSeconds(1));

    // US1 and US2, and what a Paid Checkout does to stock (007).
    [Fact]
    public async Task A_buyer_whose_payment_is_declined_tries_again_and_the_units_leave_stock()
    {
        var (merchant, mug, buyer, checkout) = await PlacedAsync(stock: 5, quantity: 2);
        await SignInAsync(buyer);
        await Page.GotoAsync($"/checkouts/{checkout.Id}");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Pay 270,000" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(ProviderPage);
        await Expect(Page.GetByText("270,000")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Decline" }).ClickAsync();

        await Expect(Page.GetByText("The last payment didn't go through.")).ToBeVisibleAsync();
        await Expect(Page.GetByText(new Regex("expires in 1[0-5]:", RegexOptions.None, TimeSpan.FromSeconds(1)))).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Pay 270,000" }).ClickAsync();
        await Page.GetByLabel("Times sent").FillAsync("3");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();

        await Expect(Page.GetByText("Paid", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByText("Your payment arrived on")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Pay" })).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Refunds" })).ToHaveCountAsync(0);

        // Buyers can buy as many as before the payment. Their Merchant sees 2 fewer in stock and none held.
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{mug.Id}");
        await Expect(visitor.GetByText("3 available")).ToBeVisibleAsync();
        var shop = await NewSignedInContextAsync(merchant);
        await Expect(async () =>
        {
            await shop.GotoAsync($"/merchant/products/{mug.Id}");
            await Expect(shop.GetByLabel("Stock")).ToHaveValueAsync("3");
            await Expect(shop.GetByRole(AriaRole.Cell, new() { Name = "0", Exact = true })).ToBeVisibleAsync();
        }).ToPassAsync();
    }

    // US1 #2
    [Fact]
    public async Task A_buyer_who_closes_the_browser_after_approving_has_still_paid()
    {
        var (_, _, buyer, checkout) = await PlacedAsync(stock: 1, quantity: 1);
        await SignInAsync(buyer);
        await Page.GotoAsync($"/checkouts/{checkout.Id}");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Pay 150,000" }).ClickAsync();
        await Page.GetByLabel("Delay in seconds").FillAsync("2");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(Page.GetByText("Waiting for the payment provider to confirm.")).ToBeVisibleAsync();
        await Page.CloseAsync();

        var later = await NewSignedInContextAsync(buyer);
        await later.GetByRole(AriaRole.Link, new() { Name = "Checkouts" }).ClickAsync();
        await Expect(later.GetByRole(AriaRole.Heading, new() { Name = "Checkouts" })).ToBeVisibleAsync();
        await later.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "150,000" }).GetByRole(AriaRole.Link).ClickAsync();

        await Expect(later).ToHaveURLAsync(CheckoutPage(checkout.Id));
        await Expect(later.GetByText("Your payment arrived on")).ToBeVisibleAsync();
    }

    // US2 #2, US3 #2 and #4
    [Fact]
    public async Task A_checkout_paid_twice_shows_the_refund_to_the_buyer_and_the_platform_operator()
    {
        var (_, _, buyer, checkout) = await PlacedAsync(stock: 1, quantity: 1);
        await SignInAsync(buyer);
        await Page.GotoAsync($"/checkouts/{checkout.Id}");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Pay 150,000" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(ProviderPage);
        var firstPayment = Page.Url;
        await Page.GetByRole(AriaRole.Link, new() { Name = "Return to MicroCommerce" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Start the payment again" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(Page.GetByText("Your payment arrived on")).ToBeVisibleAsync();

        await Page.GotoAsync(firstPayment);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(CheckoutPage(checkout.Id));

        await Expect(async () =>
        {
            await Page.ReloadAsync();
            await Expect(Page.GetByText("Refunded on")).ToBeVisibleAsync();
        }).ToPassAsync();
        await Expect(Page.GetByText("The Checkout was already Paid by another payment.")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Paid", new() { Exact = true })).ToBeVisibleAsync();

        var ops = await NewSignedInContextAsync(Accounts.Operator);
        await ops.GotoAsync("/ops");
        await ops.GetByRole(AriaRole.Link, new() { Name = "Refunds" }).ClickAsync();
        var row = ops.GetByRole(AriaRole.Row).Filter(new() { HasText = checkout.Id.ToString() });
        await Expect(row).ToContainTextAsync("150,000");
        await Expect(row).ToContainTextAsync("Complete");
    }

    private async Task<(TestAccount Merchant, CreatedProduct Mug, TestAccount Buyer, PlacedCheckout Checkout)> PlacedAsync(int stock, int quantity)
    {
        var merchant = await Accounts.CreateAsync("merchant", Ct);
        var token = await Accounts.TokenAsync(merchant, Ct);
        await Fixture.OpenMerchantAsync(token, Ct);
        var mug = await Fixture.PublishAsync(token,
            await Fixture.CreateProductAsync(token, TestRun.Unique("Paid mug"), null, [new VariantInput([], 120_000, stock)], Ct), Ct);
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        return (merchant, mug, buyer, await Fixture.PlaceCheckoutAsync(await Accounts.TokenAsync(buyer, Ct), mug, quantity, Ct));
    }
}
