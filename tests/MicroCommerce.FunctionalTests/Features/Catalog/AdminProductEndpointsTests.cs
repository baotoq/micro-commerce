using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>An Admin adds, edits and publishes Products (038).</summary>
public class AdminProductEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creating_a_product_gives_a_draft()
    {
        var admin = App.NewAdmin();
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);
        var name = CatalogTestData.Unique("Ceramic coffee mug");

        var response = await admin.PostAsJsonAsync("/api/admin/products",
            ProductHelpers.ProductRequest(name, kitchen, price: 120_000, stock: 10), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var product = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        response.Headers.Location!.ToString().ShouldBe($"/api/admin/products/{product.Id}");
        product.Name.ShouldBe(name);
        product.CategoryId.ShouldBe(kitchen);
        product.Status.ShouldBe("Draft");
        product.Version.ShouldBe(1);
        product.ImageIds.ShouldBeEmpty();
        (product.Price, product.Stock, product.Reserved).ShouldBe((120_000L, 10, 0));

        // PostgreSQL keeps microseconds, and .NET's clock on Linux is finer than that.
        var stored = await admin.ProductAsync(product.Id);
        stored.CreatedAt.ShouldBe(product.CreatedAt, TimeSpan.FromMicroseconds(1));
        stored.ShouldBeEquivalentTo(product with { CreatedAt = stored.CreatedAt });
    }

    [Fact]
    public async Task Invalid_input_names_each_invalid_field()
    {
        var admin = App.NewAdmin();
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);

        var response = await admin.PostAsJsonAsync("/api/admin/products",
            ProductHelpers.ProductRequest("", kitchen, price: 0, stock: -1), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.Order()
            .ShouldBe(["name", "price", "stock"]);
    }

    [Fact]
    public async Task An_unknown_or_non_leaf_category_is_refused_on_categoryId()
    {
        var admin = App.NewAdmin();
        var home = await CatalogTestData.SeededHomeCategoryAsync(App.Client);

        foreach (var categoryId in new[] { Guid.NewGuid(), home })
        {
            var response = await admin.PostAsJsonAsync("/api/admin/products", ProductHelpers.ProductRequest("Mug", categoryId), Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["categoryId"]);
        }
    }

    [Fact]
    public async Task Editing_keeps_the_status_and_moves_the_version_on()
    {
        var admin = App.NewAdmin();
        var product = await admin.PublishAsync(await admin.CreateSimpleProductAsync());
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);

        var response = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}", new
        {
            name = "Bigger mug",
            description = (string?)null,
            categoryId = kitchen,
            price = 150_000,
            stock = 3,
            version = product.Version,
        }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var edited = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        edited.Name.ShouldBe("Bigger mug");
        edited.Description.ShouldBeNull();
        edited.Status.ShouldBe("Published");
        edited.Version.ShouldBe(product.Version + 1);
        (edited.Price, edited.Stock).ShouldBe((150_000L, 3));
    }

    [Fact]
    public async Task Moving_to_a_non_leaf_category_is_refused()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var home = await CatalogTestData.SeededHomeCategoryAsync(App.Client);

        var response = await admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product, categoryId: home));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["categoryId"]);
    }

    [Fact]
    public async Task Publishing_and_unpublishing_move_the_status()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();

        var published = await admin.PublishAsync(product);
        published.Status.ShouldBe("Published");

        var response = await admin.PostAsJsonAsync($"/api/admin/products/{product.Id}/unpublish", new { version = published.Version }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!.Status.ShouldBe("Draft");
    }

    [Fact]
    public async Task A_stale_version_is_refused()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        await admin.PublishAsync(product);

        var edit = await admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product));
        var publish = await admin.PostAsJsonAsync($"/api/admin/products/{product.Id}/unpublish", new { version = product.Version }, Ct);

        foreach (var response in new[] { edit, publish })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemAsync()).Type.ShouldBe("product-version-conflict");
        }
    }

    [Fact]
    public async Task Of_two_parallel_edits_from_the_same_version_exactly_one_wins()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(i =>
            admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product, name: $"Edit {i}"))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
    }

    [Fact]
    public async Task The_list_shows_every_product_newest_first_with_its_price_and_stock()
    {
        var admin = App.NewAdmin();
        var draft = await admin.CreateSimpleProductAsync(price: 100_000, stock: 4);
        var published = await App.NewAdmin().PublishAsync(await admin.CreateSimpleProductAsync(price: 250_000, stock: 6));

        var page = (await admin.GetFromJsonAsync<PageDto<AdminProductSummaryDto>>("/api/admin/products?pageSize=100", Ct))!;

        // Other tests add Products at the same time.
        page.Items.Select(p => p.CreatedAt).ShouldBeInOrder(SortDirection.Descending);
        page.Items.Select(p => p.Id).Where(id => id == draft.Id || id == published.Id).ShouldBe([published.Id, draft.Id]);
        var summary = page.Items.Single(p => p.Id == published.Id);
        (summary.Status, summary.Price, summary.Stock, summary.CoverImageId).ShouldBe(("Published", 250_000L, 6, null));
        page.Items.Single(p => p.Id == draft.Id).Status.ShouldBe("Draft");
    }

    [Fact]
    public async Task An_unknown_product_is_not_found()
    {
        var admin = App.NewAdmin();

        (await admin.GetAsync($"/api/admin/products/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Every_route_needs_an_admin()
    {
        var buyer = App.ClientFor(TestActor.Buyer());
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);
        var id = Guid.NewGuid();
        var body = ProductHelpers.ProductRequest("Mug", kitchen);

        foreach (var client in new[] { buyer, App.Client })
        {
            var expected = client == App.Client ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            (await client.GetAsync("/api/admin/products", Ct)).StatusCode.ShouldBe(expected);
            (await client.PostAsJsonAsync("/api/admin/products", body, Ct)).StatusCode.ShouldBe(expected);
            (await client.GetAsync($"/api/admin/products/{id}", Ct)).StatusCode.ShouldBe(expected);
            (await client.PutAsJsonAsync($"/api/admin/products/{id}", body, Ct)).StatusCode.ShouldBe(expected);
            (await client.PostAsJsonAsync($"/api/admin/products/{id}/publish", new { version = 1 }, Ct)).StatusCode.ShouldBe(expected);
            (await client.PostAsJsonAsync($"/api/admin/products/{id}/unpublish", new { version = 1 }, Ct)).StatusCode.ShouldBe(expected);
        }
    }
}
