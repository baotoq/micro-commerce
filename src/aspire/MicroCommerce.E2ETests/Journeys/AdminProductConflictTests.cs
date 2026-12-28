using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// An Admin saves a Product that changed after the form was opened. The API refuses
/// the change and the form says why. The Products stay Draft, so they never reach the home listing.
/// </summary>
[Trait("Journey", "Admin")]
public class AdminProductConflictTests(ShopFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task An_admin_saves_a_product_opened_in_the_form()
    {
        // Arrange
        await OpenProductFormAsync();
        var newName = TestRun.Unique("Renamed vase");

        // Act
        await RenameAndSaveAsync(newName);

        // Assert
        await Expect(Page.GetByText("Saved.")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = $"Edit {newName}" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_admin_is_told_when_the_product_changed_elsewhere()
    {
        // Arrange
        var product = await OpenProductFormAsync();
        await Fixture.UploadImageAsync(product, TestImages.Png, Ct);

        // Act
        await RenameAndSaveAsync(TestRun.Unique("Renamed vase"));

        // Assert
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("This Product changed elsewhere. Reload the page and try again.");
        await Page.ReloadAsync();
        await Expect(NameField()).ToHaveValueAsync(product.Name);
    }

    private ILocator NameField() => Page.GetByLabel("Name", new() { Exact = true });

    private async Task RenameAndSaveAsync(string name)
    {
        await NameField().FillAsync(name);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
    }

    /// <summary>Signs the Admin in and opens a Draft Product in the form.</summary>
    private async Task<CreatedProduct> OpenProductFormAsync()
    {
        var product = await Fixture.CreateProductAsync(TestRun.Unique("Vase"), Ct);

        await SignInAsync(Accounts.Admin);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = product.Name }).ClickAsync();
        await Expect(NameField()).ToHaveValueAsync(product.Name);
        return product;
    }
}
