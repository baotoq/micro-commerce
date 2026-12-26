using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// A Merchant saves a Product that changed, or was removed, after the form was opened. The API refuses
/// the change and the form says why. The Products stay Draft, so they never reach the home listing.
/// </summary>
[Trait("Journey", "Merchant")]
public class MerchantProductConflictTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task A_merchant_saves_a_product_opened_in_the_form()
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
    public async Task A_merchant_is_told_when_the_product_changed_elsewhere()
    {
        // Arrange
        var (token, product) = await OpenProductFormAsync();
        await Fixture.UploadImageAsync(token, product, TestImages.Png, Ct);

        // Act
        await RenameAndSaveAsync(TestRun.Unique("Renamed vase"));

        // Assert
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("This Product changed elsewhere. Reload the page and try again.");
        await Page.ReloadAsync();
        await Expect(NameField()).ToHaveValueAsync(product.Name);
    }

    [Fact]
    public async Task A_merchant_is_told_when_a_platform_operator_removed_the_product()
    {
        // Arrange
        var (_, product) = await OpenProductFormAsync();
        await Fixture.RemoveAsync(await Accounts.TokenAsync(Accounts.Operator, Ct), product, Ct);

        // Act
        await RenameAndSaveAsync(TestRun.Unique("Renamed vase"));

        // Assert
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("A Platform Operator removed this Product, so it can no longer be changed.");
    }

    private ILocator NameField() => Page.GetByLabel("Name", new() { Exact = true });

    private async Task RenameAndSaveAsync(string name)
    {
        await NameField().FillAsync(name);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
    }

    /// <summary>Signs a fresh Merchant in and opens one of its Draft Products in the form.</summary>
    private async Task<(string Token, CreatedProduct Product)> OpenProductFormAsync()
    {
        var account = await Accounts.CreateAsync("merchant", Ct);
        var token = await Accounts.TokenAsync(account, Ct);
        await Fixture.OpenMerchantAsync(token, Ct);
        var product = await Fixture.CreateProductAsync(token, TestRun.Unique("Vase"), null, null, Ct);

        await SignInAsync(account);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Merchant Centre" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = product.Name }).ClickAsync();
        await Expect(NameField()).ToHaveValueAsync(product.Name);
        return (token, product);
    }
}
