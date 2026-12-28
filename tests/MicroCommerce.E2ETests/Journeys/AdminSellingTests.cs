namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// An Admin adds Products and puts them on sale, entirely through the browser (User Story 3).
/// </summary>
[Trait("Journey", "Admin")]
public class AdminSellingTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // US3 #3
    [Fact]
    public async Task An_admin_uploads_two_images_and_makes_the_second_the_cover()
    {
        var mug = TestRun.Unique("Mug");
        await OpenAdminAsync();
        await CreateProductInBrowserAsync(mug);

        await UploadAsync(TestImages.Png, "red.png", expectedCount: 1);
        await UploadAsync(TestImages.PngAlt, "blue.png", expectedCount: 2);
        var red = await ImageIdAsync(Images().Nth(0).Locator("img"));
        var blue = await ImageIdAsync(Images().Nth(1).Locator("img"));
        await Images().Nth(1).GetByRole(AriaRole.Button, new() { Name = "Move left" }).ClickAsync();
        // The buttons come back once the new order is saved.
        await Expect(Images().Nth(1).GetByRole(AriaRole.Button, new() { Name = "Move left" })).ToBeEnabledAsync();
        await Expect(Images().First).ToContainTextAsync("Cover");
        await PublishAsync(mug);

        // A visitor gets the second upload as the cover.
        var visitor = await OpenAsVisitorAsync(mug);
        var cover = visitor.GetByRole(AriaRole.Img, new() { Name = mug });
        await ExpectLoadedAsync(cover);
        (await ImageIdAsync(cover)).ShouldBe(blue);

        // Choosing the other image shows it large.
        await visitor.GetByRole(AriaRole.Button, new() { Name = "Show image 2" }).ClickAsync();
        await Expect(visitor.GetByRole(AriaRole.Button, new() { Name = "Show image 2" })).ToHaveAttributeAsync("aria-pressed", "true");
        await ExpectLoadedAsync(cover);
        (await ImageIdAsync(cover)).ShouldBe(red);
    }

    [Fact]
    public async Task An_admin_deletes_an_image_and_cannot_upload_another_kind_of_file()
    {
        await OpenAdminAsync();
        await CreateProductInBrowserAsync(TestRun.Unique("Mug"));
        await UploadAsync(TestImages.Png, "red.png", expectedCount: 1);

        await Page.GetByLabel("Add an image").SetInputFilesAsync(TestImages.WriteTempFile("not an image"u8.ToArray(), "notes.txt"));
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Choose a JPEG, PNG or WebP image.");
        await Expect(Images()).ToHaveCountAsync(1);

        await Images().First.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await Expect(Images()).ToHaveCountAsync(0);
        await Expect(Page.GetByText("Images (0 of 9)")).ToBeVisibleAsync();
    }

    // US3 #4
    [Fact]
    public async Task An_admin_publishes_a_product_and_a_visitor_sees_it_until_it_is_unpublished()
    {
        var mug = TestRun.Unique("Mug");
        await OpenAdminAsync();
        await CreateProductInBrowserAsync(mug);
        await UploadAsync(TestImages.Png, "red.png", expectedCount: 1);
        await PublishAsync(mug);

        var visitor = await OpenAsVisitorAsync(mug);
        await Expect(visitor.GetByText("120,000 · 5 available")).ToBeVisibleAsync();

        await RowOf(mug).GetByRole(AriaRole.Button, new() { Name = "Unpublish" }).ClickAsync();
        await Expect(RowOf(mug)).ToContainTextAsync("Draft");
        await visitor.ReloadAsync();
        await Expect(visitor.GetByText("This Product is not available.")).ToBeVisibleAsync();
    }

    // US3 #5
    [Fact]
    public async Task An_admin_sees_which_product_field_is_missing_and_nothing_is_saved()
    {
        var mug = TestRun.Unique("Mug");
        await OpenAdminAsync();
        await OpenNewProductAsync();
        await Page.GetByLabel("Category").SelectOptionAsync("Home › Kitchen");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await ExpectMissingAsync("Name");
        await Page.GetByLabel("Name", new() { Exact = true }).FillAsync(mug);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await ExpectMissingAsync("Price");
        await Page.GetByLabel("Price").FillAsync("120000");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await ExpectMissingAsync("Stock");

        await Page.GetByRole(AriaRole.Link, new() { Name = "Products", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Products" })).ToBeVisibleAsync();
        await Expect(RowOf(mug)).ToHaveCountAsync(0);
    }

    // 007: Admins see stock and what Reservations hold of it.
    [Fact]
    public async Task An_admin_sees_how_much_stock_is_reserved()
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Mug"), Ct, 120_000, 5);
        var buyer = await Accounts.TokenAsync(await Accounts.CreateAsync("buyer", Ct), Ct);
        await Fixture.AddToCartAsync(buyer, mug, 2, Ct);
        await Fixture.PlaceOrderAsync(buyer, Ct);

        await SignInAsync(Accounts.Admin);
        await Page.GotoAsync($"/admin/products/{mug.Id}");

        await Expect(Page.GetByLabel("Stock")).ToHaveValueAsync("5");
        await Expect(Page.GetByText("Unpaid Orders hold 2 of the stock.")).ToBeVisibleAsync();
    }

    private async Task OpenAdminAsync()
    {
        await SignInAsync(Accounts.Admin);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Products" })).ToBeVisibleAsync();
    }

    private async Task OpenNewProductAsync()
    {
        await Page.GetByRole(AriaRole.Link, new() { Name = "New Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "New Product" })).ToBeVisibleAsync();
    }

    /// <summary>A Draft Product, left open in the form.</summary>
    private async Task CreateProductInBrowserAsync(string name)
    {
        await OpenNewProductAsync();
        await Page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
        await Page.GetByLabel("Category").SelectOptionAsync("Home › Kitchen");
        await Page.GetByLabel("Price").FillAsync("120000");
        await Page.GetByLabel("Stock").FillAsync("5");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Edit {name}" })).ToBeVisibleAsync();
    }

    private async Task UploadAsync(byte[] image, string fileName, int expectedCount)
    {
        await Page.GetByLabel("Add an image").SetInputFilesAsync(TestImages.WriteTempFile(image, fileName));
        await Expect(Images()).ToHaveCountAsync(expectedCount);
        await Expect(Page.GetByLabel("Add an image")).ToBeEnabledAsync();
    }

    private async Task PublishAsync(string product)
    {
        await Page.GetByRole(AriaRole.Link, new() { Name = "Products", Exact = true }).ClickAsync();
        await RowOf(product).GetByRole(AriaRole.Button, new() { Name = "Publish" }).ClickAsync();
        await Expect(RowOf(product)).ToContainTextAsync("Published");
    }

    /// <summary>A signed-out visitor searches for the Product and opens it.</summary>
    private async Task<IPage> OpenAsVisitorAsync(string product)
    {
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync("/");
        await visitor.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync(product);
        await visitor.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await visitor.GetByRole(AriaRole.Link, new() { Name = product }).ClickAsync();
        await Expect(visitor.GetByRole(AriaRole.Heading, new() { Name = product })).ToBeVisibleAsync();
        return visitor;
    }

    /// <summary>The ID in the image's address, <c>/api/images/{id}/{width}</c>.</summary>
    private static async Task<Guid> ImageIdAsync(ILocator image) => Guid.Parse((await image.GetAttributeAsync("src"))!.Split('/')[3]);

    /// <summary>The browser stops the form at this field, with its own message on it.</summary>
    private async Task ExpectMissingAsync(string field)
    {
        var input = Page.GetByLabel(field, new() { Exact = true });
        await Expect(input).ToHaveJSPropertyAsync("validity.valueMissing", true);
        await Expect(input).ToBeFocusedAsync();
    }

    private ILocator Images() => Page.GetByRole(AriaRole.Listitem).Filter(new() { Has = Page.GetByRole(AriaRole.Button, new() { Name = "Move left" }) });

    private ILocator RowOf(string product) => Page.GetByRole(AriaRole.Row).Filter(new() { HasText = product });
}
