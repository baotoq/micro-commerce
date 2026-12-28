using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

public sealed record CategoryDto(Guid Id, string Name, Guid? ParentId);

/// <summary>Admins maintain the Category tree (038).</summary>
public class CategoryEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<CategoryDto> CreateAsync(HttpClient client, string name, Guid? parentId = null)
    {
        var response = await client.PostAsJsonAsync("/api/admin/categories", new { name, parentId }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var category = (await response.Content.ReadFromJsonAsync<CategoryDto>(Ct))!;
        response.Headers.Location!.ToString().ShouldBe($"/api/admin/categories/{category.Id}");
        return category;
    }

    [Fact]
    public async Task Admins_create_top_level_and_child_categories_that_appear_in_the_tree()
    {
        var admin = App.NewAdmin();
        var top = await CreateAsync(admin, CatalogTestData.Unique("Garden"));
        var child = await CreateAsync(admin, "Tools", top.Id);

        child.ParentId.ShouldBe(top.Id);
        var tree = await CatalogTestData.CategoryTreeAsync(App.Client);
        tree.Single(c => c.Id == top.Id).Children.ShouldHaveSingleItem().Name.ShouldBe("Tools");
        (await admin.GetFromJsonAsync<CategoryDto>($"/api/admin/categories/{child.Id}", Ct)).ShouldBe(child);
    }

    [Fact]
    public async Task Invalid_names_and_unknown_parents_are_refused_on_their_field()
    {
        var admin = App.NewAdmin();
        var blank = await admin.PostAsJsonAsync("/api/admin/categories", new { name = " " }, Ct);
        var tooLong = await admin.PostAsJsonAsync("/api/admin/categories", new { name = new string('n', 101) }, Ct);
        var unknownParent = await admin.PostAsJsonAsync("/api/admin/categories", new { name = "Orphan", parentId = Guid.NewGuid() }, Ct);

        (await blank.ProblemAsync()).Errors!.Keys.ShouldBe(["name"]);
        (await tooLong.ProblemAsync()).Errors!.Keys.ShouldBe(["name"]);
        unknownParent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await unknownParent.ProblemAsync()).Errors!.Keys.ShouldBe(["parentId"]);
    }

    [Fact]
    public async Task Sibling_names_are_unique_ignoring_case_including_at_the_top()
    {
        var admin = App.NewAdmin();
        var name = CatalogTestData.Unique("Pets");
        var top = await CreateAsync(admin, name);
        await CreateAsync(admin, "Food", top.Id);

        var topClash = await admin.PostAsJsonAsync("/api/admin/categories", new { name = name.ToUpperInvariant() }, Ct);
        var childClash = await admin.PostAsJsonAsync("/api/admin/categories", new { name = "FOOD", parentId = top.Id }, Ct);
        var seededClash = await admin.PostAsJsonAsync("/api/admin/categories", new { name = "home" }, Ct);

        foreach (var response in new[] { topClash, childClash, seededClash })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemAsync()).Type.ShouldBe("category-name-taken");
        }
    }

    [Fact]
    public async Task A_category_holding_products_gains_no_children_and_is_not_deleted()
    {
        var admin = App.NewAdmin();
        var leaf = await CreateAsync(admin, CatalogTestData.Unique("Toys"));
        await admin.CreateProductAsync(ProductHelpers.ProductRequest("Kite", leaf.Id));

        var addChild = await admin.PostAsJsonAsync("/api/admin/categories", new { name = "Outdoor", parentId = leaf.Id }, Ct);
        var delete = await admin.DeleteAsync($"/api/admin/categories/{leaf.Id}", Ct);

        foreach (var response in new[] { addChild, delete })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemAsync()).Type.ShouldBe("category-has-products");
        }
    }

    [Fact]
    public async Task Renaming_keeps_the_products_and_the_shop_shows_the_new_name()
    {
        var admin = App.NewAdmin();
        var leaf = await CreateAsync(admin, CatalogTestData.Unique("Books"));
        var product = await admin.PublishAsync(await admin.CreateProductAsync(ProductHelpers.ProductRequest("Novel", leaf.Id)));
        var newName = CatalogTestData.Unique("Reading");

        var response = await admin.PutAsJsonAsync($"/api/admin/categories/{leaf.Id}", new { name = newName }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CategoryDto>(Ct))!.Name.ShouldBe(newName);
        var detail = (await App.Client.GetFromJsonAsync<ProductDetailDto>($"/api/shop/products/{product.Id}", Ct))!;
        detail.Category.ShouldBe(new CategoryRefDto(leaf.Id, newName));
    }

    [Fact]
    public async Task Renaming_to_a_siblings_name_or_an_unknown_category_is_refused()
    {
        var admin = App.NewAdmin();
        var top = await CreateAsync(admin, CatalogTestData.Unique("Music"));
        await CreateAsync(admin, "Vinyl", top.Id);
        var cds = await CreateAsync(admin, "CDs", top.Id);

        var clash = await admin.PutAsJsonAsync($"/api/admin/categories/{cds.Id}", new { name = "vinyl" }, Ct);
        var unknown = await admin.PutAsJsonAsync($"/api/admin/categories/{Guid.NewGuid()}", new { name = "Anything" }, Ct);
        var blank = await admin.PutAsJsonAsync($"/api/admin/categories/{cds.Id}", new { name = "" }, Ct);

        clash.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await clash.ProblemAsync()).Type.ShouldBe("category-name-taken");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        blank.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_empty_leaves_are_deleted()
    {
        var admin = App.NewAdmin();
        var top = await CreateAsync(admin, CatalogTestData.Unique("Crafts"));
        var leaf = await CreateAsync(admin, "Yarn", top.Id);

        var withChildren = await admin.DeleteAsync($"/api/admin/categories/{top.Id}", Ct);
        withChildren.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await withChildren.ProblemAsync()).Type.ShouldBe("category-has-children");

        (await admin.DeleteAsync($"/api/admin/categories/{leaf.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetAsync($"/api/admin/categories/{leaf.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/admin/categories/{leaf.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_admins_change_the_tree()
    {
        var id = Guid.NewGuid();

        foreach (var (client, expected) in new[] { (App.ClientFor(TestActor.Buyer()), HttpStatusCode.Forbidden), (App.Client, HttpStatusCode.Unauthorized) })
        {
            (await client.PostAsJsonAsync("/api/admin/categories", new { name = "Nope" }, Ct)).StatusCode.ShouldBe(expected);
            (await client.GetAsync($"/api/admin/categories/{id}", Ct)).StatusCode.ShouldBe(expected);
            (await client.PutAsJsonAsync($"/api/admin/categories/{id}", new { name = "Nope" }, Ct)).StatusCode.ShouldBe(expected);
            (await client.DeleteAsync($"/api/admin/categories/{id}", Ct)).StatusCode.ShouldBe(expected);
        }
    }
}
