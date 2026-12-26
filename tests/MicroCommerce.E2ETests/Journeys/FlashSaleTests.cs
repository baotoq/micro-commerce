using System.Globalization;
using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Merchant schedules a Flash Sale, and people already on the Product page see it live (022 User Story 3).</summary>
[Trait("Journey", "Merchant")]
public class FlashSaleTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task A_flash_sale_appears_and_sells_on_a_page_that_is_already_open()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var token = await Accounts.TokenAsync(account, Ct);
        await Fixture.OpenMerchantAsync(token, Ct);
        var mug = await Fixture.PublishAsync(token,
            await Fixture.CreateProductAsync(token, TestRun.Unique("Flash mug"), null, [new VariantInput([], 100_000, 50)], Ct), Ct);
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/products/{mug.Id}");
        await Expect(visitor.GetByText("100,000 · 50 available")).ToBeVisibleAsync();

        await SignInAsync(account);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Merchant Centre" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Flash Sales" }).ClickAsync();
        await Page.GetByLabel("Product").SelectOptionAsync(mug.Name);
        await Page.GetByLabel("Ends").FillAsync(DateTime.Now.AddHours(1).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        await Page.GetByLabel("Default Flash Sale price").FillAsync("60000");
        await Page.GetByLabel("Default units").FillAsync("5");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Schedule Flash Sale" }).ClickAsync();
        await Expect(Page.GetByText("0 of 5 sold")).ToBeVisibleAsync();

        // Neither page below is reloaded.
        await Expect(visitor.GetByText("60,000 · 50 available")).ToBeVisibleAsync();
        await Expect(visitor.GetByText(new Regex(@"5 left · ends in \d+:\d\d", RegexOptions.None, TimeSpan.FromSeconds(1)))).ToBeVisibleAsync();

        var buyer = await NewSignedInContextAsync(await Accounts.CreateAsync("buyer", Ct));
        await buyer.GotoAsync($"/products/{mug.Id}");
        await buyer.GetByLabel("Quantity").FillAsync("2");
        await buyer.GetByRole(AriaRole.Button, new() { Name = "Add to Cart" }).ClickAsync();
        await buyer.GetByRole(AriaRole.Link, new() { Name = "View Cart" }).ClickAsync();
        await buyer.GetByRole(AriaRole.Link, new() { Name = "Go to Checkout" }).ClickAsync();
        await buyer.GetByLabel("Recipient name").FillAsync("Bea Buyer");
        await buyer.GetByLabel("Phone").FillAsync("0901234567");
        await buyer.GetByLabel("Street").FillAsync("12 Lê Lợi");
        await buyer.GetByLabel("Ward").FillAsync("Bến Thành");
        await buyer.GetByLabel("Province").SelectOptionAsync("Hồ Chí Minh");
        await buyer.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();
        await Expect(buyer.GetByText("Awaiting Payment")).ToBeVisibleAsync();

        await Expect(visitor.GetByText(new Regex("3 left"))).ToBeVisibleAsync();
    }
}
