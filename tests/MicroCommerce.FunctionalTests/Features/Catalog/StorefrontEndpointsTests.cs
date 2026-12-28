using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Anyone browses Published Products (038).</summary>
public class StorefrontEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A word no other test uses, so a search finds only this test's Products.</summary>
    private static string Token() => $"tok{Guid.NewGuid():N}"[..20];

    [Fact]
    public async Task The_list_shows_cards_without_stock()
    {
        var token = Token();
        var admin = App.NewAdmin();
        var mug = await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} mug", price: 100_000));
        var cup = await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} cup", price: 50_000));

        var response = await App.Client.GetAsync($"/api/shop/products?query={token}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldNotContain("\"stock\"");
        var page = (await response.Content.ReadFromJsonAsync<PageDto<ProductCardDto>>(Ct))!;
        page.Items.ShouldBe(
            [new(mug.Id, mug.Name, mug.CategoryId, 100_000, true, null), new(cup.Id, cup.Name, cup.CategoryId, 50_000, true, null)], ignoreOrder: true);
    }

    [Fact]
    public async Task Pages_are_newest_first_and_clamped()
    {
        var token = Token();
        var admin = App.NewAdmin();
        var created = new List<Guid>();
        for (var i = 0; i < 3; i++) created.Add((await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} mug"))).Id);

        var firstPage = await App.Client.BrowseAsync($"query={token}&pageSize=2");
        var secondPage = await App.Client.BrowseAsync($"query={token}&pageSize=2&page=2");
        var pastTheEnd = await App.Client.BrowseAsync($"query={token}&pageSize=2&page=9");
        var clamped = await App.Client.BrowseAsync($"query={token}&pageSize=500");

        firstPage.Items.Select(c => c.Id).ShouldBe([created[2], created[1]]);
        secondPage.Items.Select(c => c.Id).ShouldBe([created[0]]);
        firstPage.TotalCount.ShouldBe(3);
        pastTheEnd.Items.ShouldBeEmpty();
        pastTheEnd.TotalCount.ShouldBe(3);
        clamped.PageSize.ShouldBe(100);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    public async Task Invalid_paging_is_refused(string query) =>
        (await App.Client.GetAsync($"/api/shop/products?{query}", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

    [Fact]
    public async Task An_overlong_query_is_refused()
    {
        var response = await App.Client.GetAsync($"/api/shop/products?query={new string('a', 201)}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["query"]);
    }

    [Fact]
    public async Task Drafts_are_hidden_until_published_and_hidden_again_once_unpublished()
    {
        var token = Token();
        var admin = App.NewAdmin();
        var draft = await admin.CreateSimpleProductAsync($"{token} vase");

        (await App.Client.BrowseAsync($"query={token}")).Items.ShouldBeEmpty();
        (await App.Client.GetAsync($"/api/shop/products/{draft.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var published = await admin.PublishAsync(draft);
        (await App.Client.BrowseAsync($"query={token}")).Items.ShouldHaveSingleItem().Id.ShouldBe(draft.Id);
        (await App.Client.GetAsync($"/api/shop/products/{draft.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await admin.PostAsJsonAsync($"/api/admin/products/{draft.Id}/unpublish", new { version = published.Version }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await App.Client.BrowseAsync($"query={token}")).Items.ShouldBeEmpty();
        (await App.Client.GetAsync($"/api/shop/products/{draft.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Search_matches_word_variations_in_name_or_description_and_needs_every_word()
    {
        var token = Token();
        var admin = App.NewAdmin();
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);
        var mug = await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} Ceramic coffee mug"));
        var described = await admin.PublishAsync(await admin.CreateProductAsync(
            ProductHelpers.ProductRequest($"{token} Teapot", kitchen, description: "Pours like a dream, matches our mugs")));

        (await App.Client.BrowseAsync($"query={token} mugs")).Items.Select(c => c.Id).Order().ShouldBe(new[] { mug.Id, described.Id }.Order());
        (await App.Client.BrowseAsync($"query={token} coffee")).Items.ShouldHaveSingleItem().Id.ShouldBe(mug.Id);
        (await App.Client.BrowseAsync($"query={token} coffee teapot")).Items.ShouldBeEmpty();
        (await App.Client.BrowseAsync($"query={Token()}")).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_category_filter_includes_descendants_and_combines_with_search()
    {
        var token = Token();
        var (top, leaf) = await NewBranchAsync();
        var admin = App.NewAdmin();
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);
        var inLeaf = await admin.PublishAsync(await admin.CreateProductAsync(ProductHelpers.ProductRequest($"{token} lamp", leaf)));
        await admin.PublishAsync(await admin.CreateProductAsync(ProductHelpers.ProductRequest($"{token} lamp", kitchen)));

        (await App.Client.BrowseAsync($"categoryId={top}")).Items.ShouldHaveSingleItem().Id.ShouldBe(inLeaf.Id);
        (await App.Client.BrowseAsync($"categoryId={leaf}&query={token}")).Items.ShouldHaveSingleItem().Id.ShouldBe(inLeaf.Id);
        (await App.Client.BrowseAsync($"query={token}")).TotalCount.ShouldBe(2);
        var unknown = await App.Client.BrowseAsync($"categoryId={Guid.NewGuid()}");
        unknown.Items.ShouldBeEmpty();
        unknown.TotalCount.ShouldBe(0);
    }

    [Fact]
    public async Task The_product_page_shows_availability_but_never_stock()
    {
        var admin = App.NewAdmin();
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(App.Client);
        var product = await admin.PublishedAsync(price: 80_000, stock: 7);

        var response = await App.Client.GetAsync($"/api/shop/products/{product.Id}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldNotContain("\"stock\"");
        var detail = (await response.Content.ReadFromJsonAsync<ProductDetailDto>(Ct))!;
        (detail.Name, detail.Category, detail.Price, detail.Availability).ShouldBe((product.Name, new CategoryRefDto(kitchen, "Kitchen"), 80_000, 7));
        detail.ImageIds.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_product_out_of_stock_is_not_available()
    {
        var token = Token();
        var admin = App.NewAdmin();
        await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} jug", stock: 0));

        (await App.Client.BrowseAsync($"query={token}")).Items.ShouldHaveSingleItem().Available.ShouldBeFalse();
    }

    [Fact]
    public async Task An_unknown_product_is_not_found() =>
        (await App.Client.GetAsync($"/api/shop/products/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public async Task Searching_with_the_other_grammatical_number_finds_at_least_18_of_20_products()
    {
        (string Named, string Searched)[] pairs =
        [
            ("mug", "mugs"), ("dresses", "dress"), ("shirt", "shirts"), ("boxes", "box"), ("bottle", "bottles"),
            ("glasses", "glass"), ("knife", "knives"), ("lamps", "lamp"), ("pillow", "pillows"), ("cups", "cup"),
            ("bag", "bags"), ("watches", "watch"), ("shoe", "shoes"), ("socks", "sock"), ("phone", "phones"),
            ("laptops", "laptop"), ("plate", "plates"), ("bowls", "bowl"), ("towel", "towels"), ("brushes", "brush"),
        ];
        var token = Token();
        var admin = App.NewAdmin();
        foreach (var (named, _) in pairs) await admin.PublishAsync(await admin.CreateSimpleProductAsync($"{token} {named}"));

        var found = 0;
        foreach (var (_, searched) in pairs)
        {
            if ((await App.Client.BrowseAsync($"query={token} {searched}")).Items.Count == 1) found++;
        }

        found.ShouldBeGreaterThanOrEqualTo(18);
    }

    /// <summary>A fresh two-level branch of the Category tree: (top, leaf under it).</summary>
    private async Task<(Guid Top, Guid Leaf)> NewBranchAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var top = Category.CreateTopLevel(CategoryId.New(), CatalogTestData.Unique("Branch"));
        var leaf = Category.CreateChild(CategoryId.New(), "Leaf", top.Id);
        db.Categories.AddRange(top, leaf);
        await db.SaveChangesAsync(Ct);
        return (top.Id.Value, leaf.Id.Value);
    }
}
