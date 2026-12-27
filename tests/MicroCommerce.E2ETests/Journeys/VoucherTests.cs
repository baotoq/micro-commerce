using System.Globalization;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Merchant hands out a Voucher and Buyers use it at Checkout (022 User Stories 1 and 2).</summary>
[Trait("Journey", "Merchant")]
public class VoucherTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task A_merchant_creates_a_voucher_a_buyer_uses_it_and_the_merchant_ends_it()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var (shop, mug) = await ShopWithMugAsync(account);

        await SignInAsync(account);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Merchant Centre" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Vouchers" }).ClickAsync();
        await Expect(Page.GetByText("You have no Vouchers yet.")).ToBeVisibleAsync();
        await Page.GetByLabel("Code").FillAsync("tet2027");
        await Page.GetByLabel("Percent off").FillAsync("10");
        await Page.GetByLabel("Takes off at most").FillAsync("50000");
        await Page.GetByLabel("Minimum spend").FillAsync("200000");
        await Page.GetByLabel("Ends").FillAsync(DateTime.Now.AddDays(1).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        await Page.GetByLabel("Total uses").FillAsync("100");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Voucher" }).ClickAsync();
        var listed = Page.GetByRole(AriaRole.Listitem, new() { Name = "Voucher TET2027" });
        await Expect(listed.GetByText("10% off, at most 50,000 · minimum spend 200,000")).ToBeVisibleAsync();
        await Expect(listed.GetByText("0 of 100 used")).ToBeVisibleAsync();

        var buyer = await NewSignedInContextAsync(await Accounts.CreateAsync("buyer", Ct));
        await AddToCartAsync(buyer, mug, quantity: 1);
        await buyer.GotoAsync("/cart");
        await buyer.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" }).ClickAsync();

        // 150,000 is below the minimum, so the Buyer goes back for another one.
        await ApplyAsync(buyer, shop, "TET2027");
        await Expect(buyer.GetByText("Spend at least 200,000 at this Shop to use it.")).ToBeVisibleAsync();
        await buyer.GetByRole(AriaRole.Link, new() { Name = "Cart (1)" }).ClickAsync();
        await buyer.GetByLabel($"Quantity of {mug.Name}").FillAsync("2");
        await buyer.GetByLabel($"Quantity of {mug.Name}").PressAsync("Enter");
        await Expect(buyer.GetByText("330,000")).ToBeVisibleAsync();
        await buyer.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" }).ClickAsync();
        await ApplyAsync(buyer, shop, "TET2027");
        await Expect(buyer.GetByRole(AriaRole.Button, new() { Name = "Remove Voucher TET2027" })).ToBeVisibleAsync();
        await Expect(buyer.GetByText("300,000", new() { Exact = true }).Last).ToBeVisibleAsync();

        await PlaceAsync(buyer);
        await Expect(buyer.GetByText("Voucher TET2027: −30,000")).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Expect(listed.GetByText("1 of 100 used")).ToBeVisibleAsync();
        await listed.GetByRole(AriaRole.Button, new() { Name = "End now" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "End Voucher" }).ClickAsync();
        await Expect(listed.GetByText("Ended")).ToBeVisibleAsync();

        // The placed Checkout keeps it.
        await buyer.ReloadAsync();
        await Expect(buyer.GetByText("Voucher TET2027: −30,000")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_last_use_goes_to_one_buyer_and_the_other_can_continue_without_it()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var (shop, mug) = await ShopWithMugAsync(account);
        await Fixture.CreateVoucherAsync(await Accounts.TokenAsync(account, Ct), "LASTONE", discountAmount: 50_000, totalUses: 1, Ct);
        await SignInAsync(await Accounts.CreateAsync("buyer", Ct));
        var other = await NewSignedInContextAsync(await Accounts.CreateAsync("buyer", Ct));
        foreach (var page in new[] { Page, other })
        {
            await AddToCartAsync(page, mug, quantity: 1);
            await page.GotoAsync("/checkout");
            await ApplyAsync(page, shop, "LASTONE");
            await Expect(page.GetByText("130,000")).ToBeVisibleAsync();
        }

        await PlaceAsync(Page);
        await FillAddressAsync(other);
        await other.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();

        await Expect(other.GetByText("This Voucher is used up.")).ToBeVisibleAsync();
        await Expect(other.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" })).ToBeDisabledAsync();
        await other.GetByRole(AriaRole.Button, new() { Name = "Remove Voucher LASTONE" }).ClickAsync();
        await Expect(other.GetByText("180,000")).ToBeVisibleAsync();
        await other.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();
        await Expect(other.GetByText("Awaiting Payment")).ToBeVisibleAsync();
        await Expect(other.GetByText("Voucher LASTONE")).ToHaveCountAsync(0);

        // Each pays the total of its own Checkout, with and without the discount.
        await PayAsync(Page, "130,000");
        await PayAsync(other, "180,000");
    }

    [Fact]
    public async Task A_used_voucher_only_gets_more_uses()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var (shop, mug) = await ShopWithMugAsync(account);
        await Fixture.CreateVoucherAsync(await Accounts.TokenAsync(account, Ct), "MINUS50", discountAmount: 50_000, totalUses: 1, Ct);
        var buyer = await NewSignedInContextAsync(await Accounts.CreateAsync("buyer", Ct));
        await AddToCartAsync(buyer, mug, quantity: 1);
        await buyer.GotoAsync("/checkout");
        await ApplyAsync(buyer, shop, "MINUS50");
        await PlaceAsync(buyer);

        await SignInAsync(account);
        await Page.GotoAsync("/merchant/vouchers");
        var listed = Page.GetByRole(AriaRole.Listitem, new() { Name = "Voucher MINUS50" });
        await Expect(listed.GetByText("1 of 1 used")).ToBeVisibleAsync();
        await listed.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();
        await Expect(Page.GetByLabel("Amount off")).ToBeDisabledAsync();
        await Page.GetByLabel("Total uses").FillAsync("5");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save Voucher" }).ClickAsync();

        await Expect(listed.GetByText("1 of 5 used")).ToBeVisibleAsync();
    }

    private async Task<(OpenedMerchant Shop, CreatedProduct Mug)> ShopWithMugAsync(TestAccount account)
    {
        var token = await Accounts.TokenAsync(account, Ct);
        var shop = await Fixture.OpenMerchantAsync(token, Ct);
        var mug = await Fixture.CreateProductAsync(token, TestRun.Unique("Voucher mug"), null, [new VariantInput([], 150_000, 50)], Ct);
        return (shop, await Fixture.PublishAsync(token, mug, Ct));
    }

    private static async Task AddToCartAsync(IPage page, CreatedProduct product, int quantity)
    {
        await page.GotoAsync($"/products/{product.Id}");
        await page.GetByLabel("Quantity").FillAsync(quantity.ToString(CultureInfo.InvariantCulture));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Cart (1)" })).ToBeVisibleAsync();
    }

    private static async Task ApplyAsync(IPage page, OpenedMerchant shop, string code)
    {
        await page.GetByLabel($"Voucher code for {shop.ShopName}").FillAsync(code);
        await page.GetByRole(AriaRole.Button, new() { Name = "Apply" }).ClickAsync();
    }

    private static async Task PlaceAsync(IPage page)
    {
        await FillAddressAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();
        await Expect(page.GetByText("Awaiting Payment")).ToBeVisibleAsync();
    }

    private static async Task PayAsync(IPage page, string total)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = $"Pay {total}" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Approve" })).ToBeVisibleAsync();
        await Expect(page.GetByText(total)).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(page.GetByText("Your payment arrived on")).ToBeVisibleAsync();
    }

    private static async Task FillAddressAsync(IPage page)
    {
        await page.GetByLabel("Recipient name").FillAsync("Bea Buyer");
        await page.GetByLabel("Phone").FillAsync("0901234567");
        await page.GetByLabel("Street").FillAsync("12 Lê Lợi");
        await page.GetByLabel("Ward").FillAsync("Bến Thành");
        await page.GetByLabel("Province").SelectOptionAsync("Hồ Chí Minh");
    }
}
