using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// A Merchant sees who looked at its Products and what Buyers searched for (030). The visits are made in the
/// browser, and the figures travel from PostgreSQL through ClickHouse, so the page is refreshed until they arrive.
/// </summary>
[Trait("Journey", "Merchant")]
public class TrafficTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    private static readonly TimeSpan ReplicationLimit = TimeSpan.FromSeconds(60);

    // 030 US1 #1, #2, #3, #4 and US2 #1, #2
    [Fact]
    public async Task A_merchant_sees_the_views_of_its_own_products_but_not_its_own_visits()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var popular = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Traffic mug"), Ct);
        var other = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Traffic plate"), Ct);
        var neighbour = await Fixture.NewMerchantAsync(Ct);
        var neighboursProduct = await Fixture.PublishedProductAsync(neighbour.Token, TestRun.Unique("Neighbour mug"), Ct);

        // The Merchant's own visit comes first, so it would be among the figures by the time the others are.
        await SignInAsync(merchant.Account);
        await ViewAsync(Page, popular);
        var visitor = await NewVisitorContextAsync();
        await ViewAsync(visitor, neighboursProduct);
        await ViewAsync(visitor, popular);
        await ViewAsync(visitor, popular);
        await ViewAsync(visitor, other);
        await Fixture.UnpublishAsync(merchant.Token, other, Ct);

        await Page.GotoAsync("/merchant/traffic");
        await RefreshUntilAsync(() => Expect(Page.GetByRole(AriaRole.Strong)).ToHaveTextAsync("3", new() { Timeout = 1_000 }));

        await Expect(RowOf(popular.Name).GetByRole(AriaRole.Cell).Last).ToHaveTextAsync("2");
        await Expect(RowOf(other.Name).GetByRole(AriaRole.Cell).Last).ToHaveTextAsync("1");
        await Expect(Page.GetByText(neighboursProduct.Name)).ToHaveCountAsync(0);

        // One bar per day; today's holds every view.
        await Expect(Bars()).ToHaveCountAsync(30);
        await Expect(Bars().Last).ToHaveAccessibleNameAsync(new System.Text.RegularExpressions.Regex(": 3 views$"));
        await Page.GetByLabel("Period").SelectOptionAsync("Last 7 days");
        await Expect(Bars()).ToHaveCountAsync(7);
        await Expect(Page.GetByRole(AriaRole.Strong)).ToHaveTextAsync("3");
    }

    // 030 US3 #1, #2, #3
    [Fact]
    public async Task A_merchant_sees_popular_search_keywords_but_not_rare_ones()
    {
        // One word each, so each search finds only its own Product.
        var popular = $"kettle{TestRun.Suffix}x{TestRun.Next()}";
        var rare = $"teapot{TestRun.Suffix}x{TestRun.Next()}";
        var merchant = await Fixture.NewMerchantAsync(Ct);
        await Fixture.PublishedProductAsync(merchant.Token, $"Copper {popular}", Ct);

        // The rare one is searched first, so it would have arrived before the popular one.
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync("/");
        await SearchAsync(visitor, rare);
        await SearchAsync(visitor, rare);
        await SearchAsync(visitor, popular);
        await SearchAsync(visitor, popular.ToUpperInvariant());
        await SearchAsync(visitor, $"  {popular}  ");
        await RecordedAsync(visitor, "/views", () => visitor.GetByRole(AriaRole.Link, new() { Name = popular }).ClickAsync());

        await SignInAsync(merchant.Account);
        await Page.GotoAsync("/merchant/traffic");

        // Three searches, and the one view of this Merchant's Products they led to.
        await RefreshUntilAsync(() => Expect(KeywordRow(popular).GetByRole(AriaRole.Cell)).ToHaveTextAsync([popular, "3", "1"], new() { Timeout = 1_000 }));
        await Expect(KeywordRow(rare)).ToHaveCountAsync(0);
    }

    /// <summary>Opens the Product and waits until the visit was sent.</summary>
    private static Task ViewAsync(IPage page, CreatedProduct product) =>
        RecordedAsync(page, $"/products/{product.Id}/views", () => page.GotoAsync($"/products/{product.Id}"));

    private static Task SearchAsync(IPage page, string text) => RecordedAsync(page, "/api/marketplace/searches", async () =>
    {
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync(text);
        await page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
    });

    private static async Task RecordedAsync(IPage page, string path, Func<Task> action)
    {
        var response = await page.RunAndWaitForResponseAsync(action, r => r.Url.EndsWith(path, StringComparison.Ordinal));
        response.Status.ShouldBe(204);
    }

    private Task RefreshUntilAsync(Func<Task> assertion) =>
        EventuallyAsync(() => Page.GetByRole(AriaRole.Button, new() { Name = "Refresh" }).ClickAsync(), assertion, ReplicationLimit);

    private ILocator Bars() => Page.GetByRole(AriaRole.Group, new() { Name = "Product views by day" }).GetByRole(AriaRole.Img);

    private ILocator RowOf(string product) => Page.GetByRole(AriaRole.Row).Filter(new() { HasText = product });

    private ILocator KeywordRow(string keyword) =>
        Page.GetByRole(AriaRole.Row).Filter(new() { Has = Page.GetByRole(AriaRole.Cell, new() { Name = keyword, Exact = true }) });
}
