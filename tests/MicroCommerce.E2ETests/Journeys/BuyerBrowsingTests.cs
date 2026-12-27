using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// A Buyer finds and opens Products across Merchants (User Story 2). Data is arranged through the
/// API; the browser only browses, signed out, as a visitor would.
/// </summary>
[Trait("Journey", "Buyer")]
public class BuyerBrowsingTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // US2 #1
    [Fact]
    public async Task A_visitor_sees_published_products_from_two_merchants()
    {
        var (firstToken, firstShop) = await NewMerchantAsync();
        var (secondToken, secondShop) = await NewMerchantAsync();
        var category = await Fixture.CreateCategoryAsync("Mugs", Ct);
        var first = await PublishedProductAsync(firstToken, TestRun.Unique("Mug"), category.Id);
        var second = await PublishedProductAsync(secondToken, TestRun.Unique("Mug"), category.Id);

        await VisitCategoryAsync(category);

        await Expect(CardFor(first.Name)).ToBeVisibleAsync();
        await Expect(CardFor(second.Name)).ToBeVisibleAsync();
        await Expect(CardFor(first.Name).GetByRole(AriaRole.Link, new() { Name = firstShop.ShopName })).ToBeVisibleAsync();
        await Expect(CardFor(second.Name).GetByRole(AriaRole.Link, new() { Name = secondShop.ShopName })).ToBeVisibleAsync();
    }

    // US2 #2
    [Fact]
    public async Task A_visitor_finds_a_product_by_a_distinctive_word()
    {
        var (token, _) = await NewMerchantAsync();
        var category = await Fixture.CreateCategoryAsync("Teaware", Ct);
        var teapot = await PublishedProductAsync(token, TestRun.Unique("Zephyrine teapot"), category.Id);
        var saucer = await PublishedProductAsync(token, TestRun.Unique("Plain saucer"), category.Id);

        // Both are listed before searching, so the checks below see search results, not the home listing.
        await VisitCategoryAsync(category);
        await Expect(CardFor(saucer.Name)).ToBeVisibleAsync();
        await Expect(CardFor(teapot.Name)).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync("Zephyrine");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();

        await Expect(CardFor(saucer.Name)).ToHaveCountAsync(0);
        await Expect(CardFor(teapot.Name)).ToBeVisibleAsync();
        await Expect(Cards()).ToHaveCountAsync(1);
    }

    // US2 #3
    [Fact]
    public async Task A_visitor_sees_a_products_variants_availability_and_cover_image_but_never_stock()
    {
        var (token, shop) = await NewMerchantAsync();
        var product = await Fixture.CreateProductAsync(
            token,
            TestRun.Unique("Colour mug"),
            [new OptionInput("Colour", ["Red", "Blue"])],
            [new VariantInput(["Red"], 120_000, 5), new VariantInput(["Blue"], 150_000, 2)],
            Ct);
        product = await Fixture.UploadImageAsync(token, product, TestImages.Png, Ct);
        await Fixture.PublishAsync(token, product, Ct);

        await VisitAsync($"/products/{product.Id}");

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = product.Name })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = shop.ShopName })).ToBeVisibleAsync();

        // The cover is the first image: it carries the Product name and really rendered (8×8 PNG).
        var cover = Page.GetByRole(AriaRole.Img, new() { Name = product.Name });
        await Expect(cover).ToBeVisibleAsync();
        await Expect(cover).ToHaveJSPropertyAsync("naturalWidth", 8);
        await Expect(Page.GetByLabel("No image")).ToHaveCountAsync(0);

        await Expect(Page.GetByRole(AriaRole.Columnheader, new() { Name = "Availability" })).ToBeVisibleAsync();
        await Expect(VariantRow("Red")).ToContainTextAsync("120,000");
        await Expect(VariantRow("Red").GetByRole(AriaRole.Cell).Last).ToHaveTextAsync("5");
        await Expect(VariantRow("Blue")).ToContainTextAsync("150,000");
        await Expect(VariantRow("Blue").GetByRole(AriaRole.Cell).Last).ToHaveTextAsync("2");

        // Buyers see Availability, never stock.
        await Expect(Page.GetByRole(AriaRole.Columnheader, new() { Name = "Stock" })).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Stock")).ToHaveCountAsync(0);
    }

    // US2 #4
    [Fact]
    public async Task A_visitor_follows_a_product_to_its_shop_page()
    {
        var (token, shop) = await NewMerchantAsync();
        var first = await PublishedProductAsync(token, TestRun.Unique("Bowl"));
        var second = await PublishedProductAsync(token, TestRun.Unique("Plate"));

        await VisitAsync($"/products/{first.Id}");
        await Page.GetByRole(AriaRole.Link, new() { Name = shop.ShopName }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = shop.ShopName })).ToBeVisibleAsync();
        await Expect(CardFor(first.Name)).ToBeVisibleAsync();
        await Expect(CardFor(second.Name)).ToBeVisibleAsync();
    }

    // US2 #5
    [Fact]
    public async Task A_visitor_never_sees_draft_or_removed_products()
    {
        var (token, shop) = await NewMerchantAsync();
        var category = await Fixture.CreateCategoryAsync("Jugs", Ct);
        var draft = await Fixture.CreateProductAsync(token, TestRun.Unique("Quillback draft jug"), null, null, Ct, category.Id);
        var removed = await PublishedProductAsync(token, TestRun.Unique("Quillback removed jug"), category.Id);
        await Fixture.RemoveAsync(await Accounts.TokenAsync(Accounts.Operator, Ct), removed, Ct);
        // A Published Product of the same Shop, so the pages below are known to have loaded their listing.
        var visible = await PublishedProductAsync(token, TestRun.Unique("Visible jug"), category.Id);

        // Home listing and search: neither appears.
        await VisitCategoryAsync(category);
        await Expect(CardFor(visible.Name)).ToBeVisibleAsync();
        await Expect(CardFor(draft.Name)).ToHaveCountAsync(0);
        await Expect(CardFor(removed.Name)).ToHaveCountAsync(0);

        await Page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync("Quillback");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await Expect(CardFor(visible.Name)).ToHaveCountAsync(0);
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();

        // Shop page: only the Published Product appears.
        await Page.GotoAsync($"/shops/{shop.MerchantId}");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = shop.ShopName })).ToBeVisibleAsync();
        await Expect(CardFor(visible.Name)).ToBeVisibleAsync();
        await Expect(CardFor(draft.Name)).ToHaveCountAsync(0);
        await Expect(CardFor(removed.Name)).ToHaveCountAsync(0);

        // Direct address: the Product is not available, and its name is never shown.
        foreach (var product in new[] { draft, removed })
        {
            await Page.GotoAsync($"/products/{product.Id}");
            await Expect(Page.GetByText("This Product is not available.")).ToBeVisibleAsync();
            await Expect(Page.GetByText(product.Name)).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task A_visitors_latest_search_wins_over_a_slower_earlier_one()
    {
        // Arrange
        var (token, _) = await NewMerchantAsync();
        var category = await Fixture.CreateCategoryAsync("Lanterns", Ct);
        var lantern = await PublishedProductAsync(token, TestRun.Unique("Fennimore lantern"), category.Id);
        await VisitCategoryAsync(category);
        await Expect(CardFor(lantern.Name)).ToBeVisibleAsync();

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync(IsListingFor("Fennimore"), async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });

        // Act
        await Page.RunAndWaitForRequestAsync(() => SearchAsync("Fennimore"), r => IsListingFor("Fennimore")(r.Url));
        await SearchAsync("Nonexistentword");
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();

        var late = await Page.RunAndWaitForResponseAsync(
            () => { release.SetResult(); return Task.CompletedTask; },
            r => IsListingFor("Fennimore")(r.Url));
        await late.FinishedAsync();
        await RenderedAsync();

        // Assert
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();
        await Expect(CardFor(lantern.Name)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_visitor_on_a_later_page_starts_every_search_at_its_first_page()
    {
        // Arrange
        var (token, _) = await NewMerchantAsync();
        await PublishedProductAsync(token, TestRun.Unique("Marlowe candle"));
        await PublishedProductAsync(token, TestRun.Unique("Marlowe candle"));

        // One Product per page: two pages without publishing more than the home listing can hold.
        await Page.RouteAsync(IsListing, route => route.ContinueAsync(new() { Url = route.Request.Url.Replace("pageSize=20", "pageSize=1") }));
        var searches = new List<string>();
        Page.Request += (_, r) => { if (IsListingFor("Marlowe")(r.Url)) lock (searches) searches.Add(r.Url); };

        await VisitAsync("/");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await Expect(Page.GetByText("Page 2 of")).ToBeVisibleAsync();

        // Act
        await SearchAsync("Marlowe");

        // Assert
        await Expect(Page.GetByText("Page 1 of 2")).ToBeVisibleAsync();
        await Expect(CardFor("Marlowe candle")).ToHaveCountAsync(1);
        lock (searches) searches.ShouldAllBe(url => url.Contains("page=1&"));

        // Act: leave the search on its second page, then come back to it.
        await Page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await Expect(Page.GetByText("Page 2 of 2")).ToBeVisibleAsync();
        await SearchAsync("Nonexistentword");
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();
        lock (searches) searches.Clear();
        await SearchAsync("Marlowe");

        // Assert
        await Expect(Page.GetByText("Page 1 of 2")).ToBeVisibleAsync();
        lock (searches) searches.ShouldAllBe(url => url.Contains("page=1&"));
    }

    [Fact]
    public async Task A_visitor_filters_products_by_category_and_opens_a_sold_out_one()
    {
        var (token, _) = await NewMerchantAsync();
        var lamps = await Fixture.CreateCategoryAsync("Lamps", Ct);
        var vases = await Fixture.CreateCategoryAsync("Vases", Ct);
        var lamp = await Fixture.PublishedProductAsync(token, TestRun.Unique("Lamp"), Ct, [new VariantInput([], 80_000, 0)], categoryId: lamps.Id);
        var vase = await PublishedProductAsync(token, TestRun.Unique("Vase"), vases.Id);

        await VisitCategoryAsync(vases);
        await Expect(CardFor(vase.Name)).ToBeVisibleAsync();
        await Expect(Cards()).ToHaveCountAsync(1);
        await Page.GetByLabel("Category").SelectOptionAsync(lamps.Name);
        await Expect(CardFor(vase.Name)).ToHaveCountAsync(0);
        await Expect(CardFor(lamp.Name)).ToContainTextAsync("Sold out");

        await Page.GetByRole(AriaRole.Link, new() { Name = lamp.Name }).ClickAsync();
        await Expect(Page.GetByText("80,000 · Sold out")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_reloaded_product_page_shows_the_merchants_changes()
    {
        var (token, _) = await NewMerchantAsync();
        var bowl = await Fixture.PublishedProductAsync(token, TestRun.Unique("Bowl"), Ct, [new VariantInput([], 100_000, 5)]);
        await VisitAsync($"/products/{bowl.Id}");
        await Expect(Page.GetByText("100,000 · 5 available")).ToBeVisibleAsync();

        await Fixture.EditAsync(token, bowl, bowl.Name, new VariantInput([], 90_000, 3), Ct);
        await Page.ReloadAsync();

        await Expect(Page.GetByText("90,000 · 3 available")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_visitors_theme_choice_is_kept()
    {
        await VisitAsync("/");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Use dark theme" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Use light theme" })).ToBeVisibleAsync();

        await Page.ReloadAsync();

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Use light theme" })).ToBeVisibleAsync();
    }

    private static bool IsListing(string url) => url.Contains("/api/marketplace/products?");

    private static Func<string, bool> IsListingFor(string query) => url => IsListing(url) && url.Contains($"query={query}");

    private async Task SearchAsync(string text)
    {
        await Page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync(text);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
    }

    /// <summary>Waits until the page has painted whatever the last response changed.</summary>
    private Task RenderedAsync() =>
        Page.EvaluateAsync("() => new Promise(r => setTimeout(() => requestAnimationFrame(() => requestAnimationFrame(r)), 100))");

    private ILocator Cards() => Page.GetByRole(AriaRole.Listitem);

    private ILocator CardFor(string productName) => Cards().Filter(new() { HasText = productName });

    private ILocator VariantRow(string optionValues) =>
        Page.GetByRole(AriaRole.Row).Filter(new() { Has = Page.GetByRole(AriaRole.Cell, new() { Name = optionValues, Exact = true }) });

    /// <summary>A fresh Account that owns a newly opened Merchant, and that Account's token.</summary>
    private async Task<(string Token, OpenedMerchant Merchant)> NewMerchantAsync()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var token = await Accounts.TokenAsync(account, Ct);
        return (token, await Fixture.OpenMerchantAsync(token, Ct));
    }

    private Task<CreatedProduct> PublishedProductAsync(string token, string name, Guid? categoryId = null) =>
        Fixture.PublishedProductAsync(token, name, Ct, categoryId: categoryId);

    /// <summary>
    /// The home listing, filtered by a Category of the test's own. It shows the newest 20 Products first, so
    /// without the filter those that other tests publish could push this test's off the page.
    /// </summary>
    private async Task VisitCategoryAsync(NewCategory category)
    {
        await VisitAsync("/");
        await Page.GetByLabel("Category").SelectOptionAsync(category.Name);
    }
}
