using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// An Account opens a Shop and sells in it, entirely through the browser (User Story 3).
/// </summary>
[Trait("Journey", "Merchant")]
public class MerchantSellingTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // US3 #1
    [Fact]
    public async Task An_account_opens_a_shop_and_reaches_the_merchant_centre()
    {
        var shopName = await OpenShopInBrowserAsync();

        await Page.GetByRole(AriaRole.Link, new() { Name = "View Shop page" }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = shopName, Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByText("Handmade mugs")).ToBeVisibleAsync();
        await Expect(Page.GetByText("No Products found.")).ToBeVisibleAsync();
    }

    // US3 #2
    [Fact]
    public async Task A_merchant_creates_a_draft_product_with_two_options_and_its_variants()
    {
        var shirt = TestRun.Unique("Shirt");
        await OpenShopInBrowserAsync();
        await OpenNewProductAsync();
        await Page.GetByLabel("Name", new() { Exact = true }).FillAsync(shirt);
        await Page.GetByLabel("Category").SelectOptionAsync("Fashion › Men › Shirts");
        await AddOptionAsync(1, "Colour", "Red", "Blue");
        await AddOptionAsync(2, "Size", "S", "M");

        string[] variants = ["Red / S", "Red / M", "Blue / S", "Blue / M"];
        for (var i = 0; i < variants.Length; i++) await FillVariantAsync(variants[i], price: $"{100 + i}000", stock: $"{i + 1}");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Edit {shirt}" })).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Link, new() { Name = "Products", Exact = true }).ClickAsync();
        await Expect(RowOf(shirt)).ToContainTextAsync("Draft");
        await Expect(RowOf(shirt)).ToContainTextAsync("100,000 – 103,000");
        await Page.GetByRole(AriaRole.Link, new() { Name = shirt }).ClickAsync();
        for (var i = 0; i < variants.Length; i++)
        {
            await Expect(Page.GetByLabel($"{variants[i]} price")).ToHaveValueAsync($"{100 + i}000");
            await Expect(Page.GetByLabel($"{variants[i]} stock")).ToHaveValueAsync($"{i + 1}");
        }
    }

    // US3 #3
    [Fact]
    public async Task A_merchant_uploads_two_images_and_makes_the_second_the_cover()
    {
        var mug = TestRun.Unique("Mug");
        await OpenShopInBrowserAsync();
        await CreateProductInBrowserAsync(mug);

        await UploadAsync(TestImages.Png, "red.png", expectedCount: 1);
        await UploadAsync(TestImages.PngAlt, "blue.png", expectedCount: 2);
        await Images().Nth(1).GetByRole(AriaRole.Button, new() { Name = "Move left" }).ClickAsync();
        // The buttons come back once the new order is saved.
        await Expect(Images().Nth(1).GetByRole(AriaRole.Button, new() { Name = "Move left" })).ToBeEnabledAsync();
        await Expect(Images().First).ToContainTextAsync("Cover");
        await PublishAsync(mug);

        // A visitor gets the second upload as the cover.
        var visitor = await OpenAsVisitorAsync(mug);
        var cover = visitor.GetByRole(AriaRole.Img, new() { Name = mug });
        await Expect(cover).ToHaveJSPropertyAsync("naturalWidth", 8);
        (await ImageBytesAsync(visitor, cover)).ShouldBe(TestImages.PngAlt);

        // Choosing the other image shows it large.
        await visitor.GetByRole(AriaRole.Button, new() { Name = "Show image 2" }).ClickAsync();
        await Expect(visitor.GetByRole(AriaRole.Button, new() { Name = "Show image 2" })).ToHaveAttributeAsync("aria-pressed", "true");
        (await ImageBytesAsync(visitor, cover)).ShouldBe(TestImages.Png);
    }

    [Fact]
    public async Task A_merchant_deletes_an_image_and_cannot_upload_another_kind_of_file()
    {
        await OpenShopInBrowserAsync();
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
    public async Task A_merchant_publishes_a_product_and_a_visitor_sees_it_until_it_is_unpublished()
    {
        var mug = TestRun.Unique("Mug");
        var shopName = await OpenShopInBrowserAsync();
        await CreateProductInBrowserAsync(mug);
        await UploadAsync(TestImages.Png, "red.png", expectedCount: 1);
        await PublishAsync(mug);

        var visitor = await OpenAsVisitorAsync(mug);
        await Expect(visitor.GetByText("120,000 · 5 available")).ToBeVisibleAsync();
        await visitor.GetByRole(AriaRole.Link, new() { Name = shopName }).ClickAsync();
        await Expect(visitor.GetByRole(AriaRole.Heading, new() { Name = shopName })).ToBeVisibleAsync();
        await Expect(visitor.GetByRole(AriaRole.Link, new() { Name = mug })).ToBeVisibleAsync();

        await RowOf(mug).GetByRole(AriaRole.Button, new() { Name = "Unpublish" }).ClickAsync();
        await Expect(RowOf(mug)).ToContainTextAsync("Draft");
        await visitor.ReloadAsync();
        await Expect(visitor.GetByText("No Products found.")).ToBeVisibleAsync();
    }

    // US3 #5
    [Fact]
    public async Task A_merchant_sees_which_product_field_is_missing_and_nothing_is_saved()
    {
        await OpenShopInBrowserAsync();
        await OpenNewProductAsync();
        await Page.GetByLabel("Category").SelectOptionAsync("Home › Kitchen");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await ExpectMissingAsync("Name");

        // The API names what the browser doesn't check.
        await Page.GetByLabel("Name", new() { Exact = true }).FillAsync(TestRun.Unique("Mug"));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Default" }).GetByRole(AriaRole.Alert)).ToHaveCountAsync(3);

        await Page.GetByRole(AriaRole.Link, new() { Name = "Products", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("You have no Products yet.")).ToBeVisibleAsync();
    }

    // US3 #5
    [Fact]
    public async Task An_account_sees_which_shop_field_is_missing_and_owns_no_merchant()
    {
        await SignInAsync(await Accounts.CreateAsync("merchant", Ct));
        await Page.GetByRole(AriaRole.Link, new() { Name = "Open your Shop" }).ClickAsync();
        await FillShopAsync(TestRun.Unique("Sunny Mugs"));
        await Page.GetByLabel("Province").FillAsync("");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Open your Shop" }).ClickAsync();

        await ExpectMissingAsync("Province");
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Open your Shop" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Merchant Centre" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_shop_name_belongs_to_one_merchant()
    {
        var other = await Fixture.NewMerchantAsync(Ct);
        await SignInAsync(await Accounts.CreateAsync("merchant", Ct));
        await Page.GetByRole(AriaRole.Link, new() { Name = "Open your Shop" }).ClickAsync();
        await FillShopAsync(other.ShopName.ToUpperInvariant());
        await Page.GetByRole(AriaRole.Button, new() { Name = "Open your Shop" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("That Shop name is taken. Try another one.");

        // What was typed is still there: only the name changes.
        var shopName = TestRun.Unique("Sunny Mugs");
        await Page.GetByLabel("Shop name").FillAsync(shopName);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Open your Shop" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Merchant Centre: {shopName}" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_merchant_edits_its_shop_and_visitors_see_the_new_details()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        await SignInAsync(merchant.Account);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Merchant Centre" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Shop profile" }).ClickAsync();
        await Expect(Page.GetByLabel("Street")).ToHaveValueAsync("12 Le Loi");

        var newName = TestRun.Unique("Moonlit Mugs");
        await Page.GetByLabel("Shop name").FillAsync(newName);
        await Page.GetByLabel("Description").FillAsync("Open late");
        await Page.GetByLabel("Street").FillAsync("34 Hai Ba Trung");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Merchant Centre: {newName}" })).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(Page.GetByLabel("Street")).ToHaveValueAsync("34 Hai Ba Trung");
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/shops/{merchant.MerchantId}");
        await Expect(visitor.GetByRole(AriaRole.Heading, new() { Name = newName })).ToBeVisibleAsync();
        await Expect(visitor.GetByText("Open late")).ToBeVisibleAsync();
    }

    // 007: Merchants see stock and what Reservations hold of it.
    [Fact]
    public async Task A_merchant_sees_how_much_stock_is_reserved()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var mug = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Mug"), Ct, [new VariantInput([], 120_000, 5)]);
        var buyer = await Accounts.TokenAsync(await Accounts.CreateAsync("buyer", Ct), Ct);
        await Fixture.AddToCartAsync(buyer, mug, 2, Ct);
        await Fixture.PlaceCheckoutAsync(buyer, Ct);

        await SignInAsync(merchant.Account);
        await Page.GotoAsync($"/merchant/products/{mug.Id}");

        await Expect(Page.GetByLabel("Default stock")).ToHaveValueAsync("5");
        await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Default" }).GetByRole(AriaRole.Cell).Last).ToHaveTextAsync("2");
    }

    /// <summary>Signs a fresh Account in and opens its Shop; returns the Shop name.</summary>
    private async Task<string> OpenShopInBrowserAsync()
    {
        var shopName = TestRun.Unique("Sunny Mugs");
        await SignInAsync(await Accounts.CreateAsync("merchant", Ct));
        await Page.GetByRole(AriaRole.Link, new() { Name = "Open your Shop" }).ClickAsync();
        await FillShopAsync(shopName);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Open your Shop" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Merchant Centre: {shopName}" })).ToBeVisibleAsync();
        return shopName;
    }

    private async Task FillShopAsync(string shopName)
    {
        await Page.GetByLabel("Shop name").FillAsync(shopName);
        await Page.GetByLabel("Description").FillAsync("Handmade mugs");
        await Page.GetByLabel("Street").FillAsync("12 Le Loi");
        await Page.GetByLabel("District").FillAsync("District 1");
        await Page.GetByLabel("Province").FillAsync("Ho Chi Minh City");
    }

    private async Task OpenNewProductAsync()
    {
        await Page.GetByRole(AriaRole.Link, new() { Name = "New Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "New Product" })).ToBeVisibleAsync();
    }

    /// <summary>A Draft Product with its default Variant, left open in the form.</summary>
    private async Task CreateProductInBrowserAsync(string name)
    {
        await OpenNewProductAsync();
        await Page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
        await Page.GetByLabel("Category").SelectOptionAsync("Home › Kitchen");
        await FillVariantAsync("Default", "120000", "5");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Product" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Edit {name}" })).ToBeVisibleAsync();
    }

    private async Task AddOptionAsync(int number, string name, params string[] values)
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add option" }).ClickAsync();
        await Page.GetByLabel($"Option {number} name").FillAsync(name);
        foreach (var value in values)
        {
            await Page.GetByLabel($"Option {number} new value").FillAsync(value);
            await Page.GetByLabel($"Option {number} new value").PressAsync("Enter");
        }
    }

    private async Task FillVariantAsync(string variant, string price, string stock)
    {
        await Page.GetByLabel($"{variant} price").FillAsync(price);
        await Page.GetByLabel($"{variant} stock").FillAsync(stock);
        await Page.GetByLabel($"{variant} weightGrams").FillAsync("400");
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

    private static async Task<byte[]> ImageBytesAsync(IPage page, ILocator image)
    {
        var response = await page.APIRequest.GetAsync((await image.GetAttributeAsync("src"))!);
        response.Ok.ShouldBeTrue($"The image answered {response.Status}.");
        return await response.BodyAsync();
    }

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
