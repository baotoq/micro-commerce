using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// A Buyer finds and opens Products (User Story 2). Data is arranged through the
/// API; the browser only browses, signed out, as a visitor would.
/// </summary>
[Trait("Journey", "Buyer")]
public class BuyerBrowsingTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // US2 #1
    [Fact]
    public async Task A_visitor_sees_published_products_()
    {
        var category = await Fixture.CreateCategoryAsync("Mugs", Ct);
        var first = await PublishedProductAsync(TestRun.Unique("Mug"), category.Id);
        var second = await PublishedProductAsync(TestRun.Unique("Mug"), category.Id);

        await VisitCategoryAsync(category);

        await Expect(CardFor(first.Name)).ToBeVisibleAsync();
        await Expect(CardFor(second.Name)).ToBeVisibleAsync();
    }

    // US2 #2
    [Fact]
    public async Task A_visitor_finds_a_product_by_a_distinctive_word()
    {
        var category = await Fixture.CreateCategoryAsync("Teaware", Ct);
        var teapot = await PublishedProductAsync(TestRun.Unique("Zephyrine teapot"), category.Id);
        var saucer = await PublishedProductAsync(TestRun.Unique("Plain saucer"), category.Id);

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
    public async Task A_visitor_sees_a_products_price_availability_and_cover_image_but_never_stock()
    {
        var product = await Fixture.CreateProductAsync(TestRun.Unique("Colour mug"), Ct, price: 150_000, stock: 2);
        product = await Fixture.UploadImageAsync(product, TestImages.Png, Ct);
        await Fixture.PublishAsync(product, Ct);

        await VisitAsync($"/products/{product.Id}");

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = product.Name })).ToBeVisibleAsync();

        // The cover is the first image: it carries the Product name and really rendered.
        var cover = Page.GetByRole(AriaRole.Img, new() { Name = product.Name });
        await Expect(cover).ToBeVisibleAsync();
        await ExpectLoadedAsync(cover);
        await Expect(Page.GetByRole(AriaRole.Article).GetByLabel("No image")).ToHaveCountAsync(0);

        await Expect(Page.GetByText("150,000 · 2 available")).ToBeVisibleAsync();

        // Buyers see Availability, never stock.
        await Expect(Page.GetByText("Stock")).ToHaveCountAsync(0);
    }

    // US2 #5
    [Fact]
    public async Task A_visitor_never_sees_draft_or_unpublished_products()
    {
        var category = await Fixture.CreateCategoryAsync("Jugs", Ct);
        var draft = await Fixture.CreateProductAsync(TestRun.Unique("Quillback draft jug"), Ct, categoryId: category.Id);
        var unpublished = await PublishedProductAsync(TestRun.Unique("Quillback unpublished jug"), category.Id);
        await Fixture.UnpublishAsync(unpublished, Ct);
        // A Published Product, so the listing below is known to have loaded.
        var visible = await PublishedProductAsync(TestRun.Unique("Visible jug"), category.Id);

        // Home listing and search: neither appears.
        await VisitCategoryAsync(category);
        await Expect(CardFor(visible.Name)).ToBeVisibleAsync();
        await Expect(CardFor(draft.Name)).ToHaveCountAsync(0);
        await Expect(CardFor(unpublished.Name)).ToHaveCountAsync(0);

        await Page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync("Quillback");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await Expect(CardFor(visible.Name)).ToHaveCountAsync(0);
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();

        // Direct address: the Product is not available, and its name is never shown.
        foreach (var product in new[] { draft, unpublished })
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
        var category = await Fixture.CreateCategoryAsync("Lanterns", Ct);
        var lantern = await PublishedProductAsync(TestRun.Unique("Fennimore lantern"), category.Id);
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
        await PublishedProductAsync(TestRun.Unique("Marlowe candle"));
        await PublishedProductAsync(TestRun.Unique("Marlowe candle"));

        await ShowOneProductPerPageAsync(Page);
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
    public async Task A_visitor_who_goes_back_from_a_product_finds_the_search_as_it_was()
    {
        // Arrange
        var category = await Fixture.CreateCategoryAsync("Kettles", Ct);
        var kettle = await PublishedProductAsync(TestRun.Unique("Halloway kettle"), category.Id);
        await PublishedProductAsync(TestRun.Unique("Halloway kettle"), category.Id);
        await PublishedProductAsync(TestRun.Unique("Plain kettle"), category.Id);
        await ShowOneProductPerPageAsync(Page);
        await VisitCategoryAsync(category);
        await SearchAsync("Halloway");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await ExpectSecondPageAsync(Page);

        // Act
        await Page.GetByRole(AriaRole.Link, new() { Name = kettle.Name }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = kettle.Name })).ToBeVisibleAsync();
        await Page.GoBackAsync();

        // Assert
        await ExpectSecondPageAsync(Page);

        // Act: someone else opens the same address.
        var visitor = await NewVisitorContextAsync();
        await ShowOneProductPerPageAsync(visitor);
        await visitor.GotoAsync(Page.Url);

        // Assert
        await ExpectSecondPageAsync(visitor);

        async Task ExpectSecondPageAsync(IPage page)
        {
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = kettle.Name })).ToBeVisibleAsync();
            await Expect(page.GetByText("Page 2 of 2")).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" })).ToHaveValueAsync("Halloway");
            await Expect(page.GetByLabel("Category")).ToHaveValueAsync($"{category.Id}");
        }
    }

    [Fact]
    public async Task A_visitor_filters_products_by_category_and_opens_a_sold_out_one()
    {
        var lamps = await Fixture.CreateCategoryAsync("Lamps", Ct);
        var vases = await Fixture.CreateCategoryAsync("Vases", Ct);
        var lamp = await Fixture.PublishedProductAsync(TestRun.Unique("Lamp"), Ct, 80_000, 0, categoryId: lamps.Id);
        var vase = await PublishedProductAsync(TestRun.Unique("Vase"), vases.Id);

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
    public async Task A_visitor_goes_from_one_product_to_another_like_it()
    {
        var category = await Fixture.CreateCategoryAsync("Teapots", Ct);
        var teapot = await PublishedProductAsync(TestRun.Unique("Teapot"), category.Id);
        var other = await PublishedProductAsync(TestRun.Unique("Teapot"), category.Id);
        await VisitAsync($"/products/{teapot.Id}");

        var recommended = Page.GetByRole(AriaRole.Region, new() { Name = "You may also like" });
        await Expect(recommended.GetByRole(AriaRole.Link, new() { Name = teapot.Name })).ToHaveCountAsync(0);
        await recommended.GetByRole(AriaRole.Link, new() { Name = other.Name }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = other.Name })).ToBeVisibleAsync();
        await Expect(recommended.GetByRole(AriaRole.Link, new() { Name = teapot.Name })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_reloaded_product_page_shows_the_admins_changes()
    {
        var bowl = await Fixture.PublishedProductAsync(TestRun.Unique("Bowl"), Ct, 100_000, 5);
        await VisitAsync($"/products/{bowl.Id}");
        await Expect(Page.GetByText("100,000 · 5 available")).ToBeVisibleAsync();

        await Fixture.EditAsync(bowl, bowl.Name, 90_000, Ct);
        await Fixture.SetStockAsync(bowl, 3, Ct);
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

    private static bool IsListing(string url) => url.Contains("/api/catalog/shop/products?");

    private static Func<string, bool> IsListingFor(string query) => url => IsListing(url) && url.Contains($"query={query}");

    /// <summary>Two Products make two pages, so a test needn't publish more than the home listing can hold.</summary>
    private static Task ShowOneProductPerPageAsync(IPage page) =>
        page.RouteAsync(IsListing, route => route.ContinueAsync(new() { Url = route.Request.Url.Replace("pageSize=20", "pageSize=1") }));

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

    private Task<CreatedProduct> PublishedProductAsync(string name, Guid? categoryId = null) =>
        Fixture.PublishedProductAsync(name, Ct, categoryId: categoryId);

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
