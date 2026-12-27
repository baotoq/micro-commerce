using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// A Platform Operator maintains Categories and removes Products, and nobody else can (User Story 4). Each
/// test uses its own top-level Category: the starter ones hold other tests' Products.
/// </summary>
[Trait("Journey", "PlatformOperator")]
public class PlatformOperatorTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // US4 #1
    [Fact]
    public async Task A_platform_operator_adds_a_child_category_that_merchants_can_choose()
    {
        var parent = TestRun.Unique("Garden");
        var child = TestRun.Unique("Teaware");
        await OpenOperationsAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Add top-level Category" }).ClickAsync();
        await SaveNameAsync(parent);
        await ActOnAsync("Add a child to", parent);
        await SaveNameAsync(child);

        // The child is inside its parent's list item.
        await Expect(Page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = parent }).GetByRole(AriaRole.Listitem)).ToContainTextAsync(child);

        var merchant = await NewSignedInContextAsync((await Fixture.NewMerchantAsync(Ct)).Account);
        await merchant.GotoAsync("/merchant/products/new");
        await merchant.GetByLabel("Category").SelectOptionAsync($"{parent} › {child}");
    }

    [Fact]
    public async Task A_platform_operator_renames_and_deletes_a_category()
    {
        var category = await Fixture.CreateCategoryAsync("Garden", Ct);
        var newName = TestRun.Unique("Patio");
        await OpenOperationsAsync();

        await ActOnAsync("Rename", category.Name);
        await Expect(Page.GetByLabel("Category name")).ToHaveValueAsync(category.Name);
        await SaveNameAsync(newName);
        await Expect(CategoryButton("Rename", newName)).ToBeVisibleAsync();
        await Expect(CategoryButton("Rename", category.Name)).ToHaveCountAsync(0);

        // Cancelling keeps it.
        await ActOnAsync("Delete", newName);
        await Page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Expect(CategoryButton("Delete", newName)).ToBeVisibleAsync();

        await DeleteAsync(newName);
        await Expect(CategoryButton("Delete", newName)).ToHaveCountAsync(0);
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync("/");
        await Expect(visitor.GetByLabel("Category")).ToContainTextAsync("Home › Kitchen");
        await Expect(visitor.GetByLabel("Category")).Not.ToContainTextAsync(newName);
    }

    [Fact]
    public async Task A_category_that_is_in_use_cannot_be_deleted_or_split_and_siblings_have_different_names()
    {
        var category = await Fixture.CreateCategoryAsync("Garden", Ct);
        var merchant = await Fixture.NewMerchantAsync(Ct);
        await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Trowel"), Ct, categoryId: category.Id);
        await OpenOperationsAsync();
        var alert = Page.GetByRole(AriaRole.Alert);

        await DeleteAsync(category.Name);
        await Expect(alert).ToContainTextAsync("That Category holds Products");
        await Expect(CategoryButton("Delete", category.Name)).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Add top-level Category" }).ClickAsync();
        await SaveNameAsync(category.Name);
        await Expect(alert).ToHaveTextAsync("A sibling Category already has that name.");

        await ActOnAsync("Add a child to", category.Name);
        await SaveNameAsync(TestRun.Unique("Tools"));
        await Expect(alert).ToContainTextAsync("That Category holds Products");

        // A starter Category with children.
        await DeleteAsync("Electronics");
        await Expect(alert).ToContainTextAsync("That Category has child Categories");
    }

    // US4 #2
    [Fact]
    public async Task A_platform_operator_removes_a_product_and_visitors_no_longer_see_it()
    {
        var merchant = await Fixture.NewMerchantAsync(Ct);
        var product = await Fixture.PublishedProductAsync(merchant.Token, TestRun.Unique("Prohibited mug"), Ct);
        var visitor = await NewVisitorContextAsync();
        await visitor.GotoAsync($"/shops/{merchant.MerchantId}");
        await Expect(visitor.GetByRole(AriaRole.Link, new() { Name = product.Name })).ToBeVisibleAsync();

        await OpenOperationsAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Products", Exact = true }).ClickAsync();
        await LookUpAsync(Guid.NewGuid());
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("No Product has that ID.");
        await LookUpAsync(product.Id);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = product.Name })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Remove from the Marketplace" }).ClickAsync();
        await Page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Removed by a Platform Operator")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Remove from the Marketplace" })).ToHaveCountAsync(0);

        await visitor.ReloadAsync();
        await Expect(visitor.GetByText("No Products found.")).ToBeVisibleAsync();
        await visitor.GotoAsync("/");
        await visitor.GetByRole(AriaRole.Searchbox, new() { Name = "Search Products" }).FillAsync(product.Name);
        await visitor.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await Expect(visitor.GetByText("No Products found.")).ToBeVisibleAsync();
        await visitor.GotoAsync($"/products/{product.Id}");
        await Expect(visitor.GetByText("This Product is not available.")).ToBeVisibleAsync();

        // Its Merchant sees why it is gone, and can't publish it again.
        var owner = await NewSignedInContextAsync(merchant.Account);
        await owner.GotoAsync("/merchant");
        var row = owner.GetByRole(AriaRole.Row).Filter(new() { HasText = product.Name });
        await Expect(row).ToContainTextAsync("Removed by a Platform Operator");
        await Expect(row.GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
    }

    // US4 #3 (FR-011)
    [Fact]
    public async Task An_account_without_the_platform_operator_role_is_refused_the_platform_operator_area()
    {
        await SignInAsync(Accounts.Buyer);
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Platform operations" })).ToHaveCountAsync(0);

        foreach (var path in new[] { "/ops", "/ops/products" })
        {
            await Page.GotoAsync(path);

            await Expect(Page.GetByText("Only Platform Operators can use this area.")).ToBeVisibleAsync();
            await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Add top-level Category" })).ToHaveCountAsync(0);
            await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Look up" })).ToHaveCountAsync(0);
        }
    }

    private async Task OpenOperationsAsync()
    {
        await SignInAsync(Accounts.Operator);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Platform operations" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Categories" })).ToBeVisibleAsync();
    }

    private ILocator CategoryButton(string action, string category) =>
        Page.GetByRole(AriaRole.Button, new() { Name = $"{action} {category}", Exact = true });

    private Task ActOnAsync(string action, string category) => CategoryButton(action, category).ClickAsync();

    private async Task SaveNameAsync(string name)
    {
        await Page.GetByLabel("Category name").FillAsync(name);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
    }

    private async Task DeleteAsync(string category)
    {
        await ActOnAsync("Delete", category);
        await Page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
    }

    private async Task LookUpAsync(Guid productId)
    {
        await Page.GetByLabel("Product ID").FillAsync(productId.ToString());
        await Page.GetByRole(AriaRole.Button, new() { Name = "Look up" }).ClickAsync();
    }
}
