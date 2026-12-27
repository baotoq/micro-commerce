using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A whole purchase in the browser, from the Product's page to the email that says it is paid (006, 008, 009 and 019).</summary>
[Trait("Journey", "Buyer")]
public class BuyerPurchaseTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    private static readonly Regex CheckoutPage = new("/checkouts/[0-9a-f-]{36}$", RegexOptions.None, TimeSpan.FromSeconds(1));

    [Fact]
    public async Task A_buyer_fills_the_cart_checks_out_pays_and_is_told_once_in_the_bell_and_by_email()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var mug = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Purchased mug"), Ct, [new VariantInput([], 120_000, 1)]);
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        await SignInAsync(buyer);

        await Page.GotoAsync($"/products/{mug.Id}");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "View Cart" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = mug.Name })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" }).ClickAsync();
        await Page.FillDeliveryAddressAsync();
        await Page.PlaceCheckoutAsync();
        await Expect(Page.GetByText("Awaiting Payment")).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(CheckoutPage);
        var checkout = Page.Url;

        // The provider confirms three times, as real ones may. The Buyer must still be told once.
        await Page.GetByRole(AriaRole.Button, new() { Name = "Pay 150,000" }).ClickAsync();
        await Page.GetByLabel("Times sent").FillAsync("3");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(Page.GetByText("Your payment arrived on")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Notifications, 1 unread" }).ClickAsync();
        await Page.GetByRole(AriaRole.Menuitem, new() { Name = "Payment received" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(checkout);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true })).ToBeVisibleAsync();

        var email = await Fixture.FirstEmailToAsync(buyer, Ct);
        email.Subject.ShouldBe("Payment received");
        await Page.GotoAsync(Fixture.EmailPage(email));
        await Expect(Page.GetByText("Your Checkout of 150,000 is paid.")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "See it on MicroCommerce" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(checkout);
        await Expect(Page.GetByText("Paid", new() { Exact = true })).ToBeVisibleAsync();

        // Last, so that a second email has had time to arrive.
        (await Fixture.EmailsToAsync(buyer, Ct)).ShouldHaveSingleItem();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true })).ToBeVisibleAsync();
    }
}
