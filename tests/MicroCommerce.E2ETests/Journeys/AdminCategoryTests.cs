using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// An Admin maintains Categories, and nobody but Admins gets into the admin area (User Story 4). Each
/// test uses its own top-level Category: the starter ones hold other tests' Products.
/// </summary>
[Trait("Journey", "Admin")]
public class AdminCategoryTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // US4 #1
    [Fact]
    public async Task An_admin_adds_a_child_category_that_a_new_product_can_have()
    {
        var parent = TestRun.Unique("Garden");
        var child = TestRun.Unique("Teaware");
        await OpenCategoriesAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Add top-level Category" }).ClickAsync();
        await SaveNameAsync(parent);
        await ActOnAsync("Add a child to", parent);
        await SaveNameAsync(child);

        // The child is inside its parent's list item.
        await Expect(Page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = parent }).GetByRole(AriaRole.Listitem)).ToContainTextAsync(child);

        await Page.GotoAsync("/admin/products/new");
        await Page.GetByLabel("Category").SelectOptionAsync($"{parent} › {child}");
    }

    [Fact]
    public async Task An_admin_renames_and_deletes_a_category()
    {
        var category = await Fixture.CreateCategoryAsync("Garden", Ct);
        var newName = TestRun.Unique("Patio");
        await OpenCategoriesAsync();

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
        await Fixture.PublishedProductAsync(TestRun.Unique("Trowel"), Ct, categoryId: category.Id);
        await OpenCategoriesAsync();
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

    // US4 #3 (FR-011)
    [Fact]
    public async Task An_account_that_is_no_admin_is_refused_the_admin_area()
    {
        await SignInAsync(Accounts.Buyer);
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true })).ToHaveCountAsync(0);

        foreach (var path in new[] { "/admin", "/admin/orders", "/admin/categories", "/admin/refunds" })
        {
            await Page.GotoAsync(path);

            await Expect(Page.GetByText("Only Admins can use this area.")).ToBeVisibleAsync();
            await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Add top-level Category" })).ToHaveCountAsync(0);
            await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "New Product" })).ToHaveCountAsync(0);
        }
    }

    private async Task OpenCategoriesAsync()
    {
        await SignInAsync(Accounts.Admin);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Categories" }).ClickAsync();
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
}
