using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Admins add, reorder and remove Product images (038). The files are in Media, which the API never asks.</summary>
public class ProductImageEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Images_are_appended_in_order()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await admin.AddImageOkAsync(product.Id, first);
        var withTwo = await admin.AddImageOkAsync(product.Id, second);

        withTwo.ImageIds.ShouldBe([first, second]);
        withTwo.Version.ShouldBe(product.Version + 2);
    }

    [Fact]
    public async Task Adding_the_same_image_again_changes_nothing()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var image = Guid.NewGuid();
        var once = await admin.AddImageOkAsync(product.Id, image);

        var twice = await admin.AddImageOkAsync(product.Id, image);

        twice.ImageIds.ShouldBe([image]);
        twice.Version.ShouldBe(once.Version);
    }

    [Fact]
    public async Task Two_products_can_share_an_image()
    {
        var admin = App.NewAdmin();
        var image = Guid.NewGuid();

        foreach (var product in new[] { await admin.CreateSimpleProductAsync(), await admin.CreateSimpleProductAsync() })
            (await admin.AddImageOkAsync(product.Id, image)).ImageIds.ShouldBe([image]);
    }

    [Fact]
    public async Task An_image_without_an_id_or_for_an_unknown_product_is_refused()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();

        var noId = await admin.AddImageAsync(product.Id, Guid.Empty);
        var noProduct = await admin.AddImageAsync(Guid.NewGuid(), Guid.NewGuid());

        noId.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await noId.ProblemAsync()).Errors!.Keys.ShouldBe(["imageId"]);
        noProduct.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_tenth_image_is_refused_and_leaves_the_images_unchanged()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        for (var i = 0; i < 9; i++) await admin.AddImageOkAsync(product.Id);

        var tenth = await admin.AddImageAsync(product.Id, Guid.NewGuid());

        tenth.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await tenth.ProblemAsync()).Type.ShouldBe("image-limit-reached");
        (await admin.ProductAsync(product.Id)).ImageIds.Count.ShouldBe(9);
    }

    [Fact]
    public async Task Of_two_parallel_additions_at_eight_images_exactly_one_succeeds()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        for (var i = 0; i < 8; i++) await admin.AddImageOkAsync(product.Id);

        var responses = await Task.WhenAll(admin.AddImageAsync(product.Id, Guid.NewGuid()), admin.AddImageAsync(product.Id, Guid.NewGuid()));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
        (await admin.ProductAsync(product.Id)).ImageIds.Count.ShouldBe(9);
    }

    [Fact]
    public async Task Reordering_changes_the_cover_buyers_see()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync(CatalogTestData.Unique("Vase"));
        await admin.AddImageOkAsync(product.Id);
        await admin.AddImageOkAsync(product.Id);
        var three = await admin.AddImageOkAsync(product.Id);
        Guid[] order = [three.ImageIds[2], three.ImageIds[0], three.ImageIds[1]];

        var response = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order", new { imageIds = order, version = three.Version }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var reordered = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        reordered.ImageIds.ShouldBe(order);
        await admin.PublishAsync(reordered);
        var detail = (await App.Client.GetFromJsonAsync<ProductDetailDto>($"/api/shop/products/{product.Id}", Ct))!;
        detail.ImageIds.ShouldBe(order);
        (await App.Client.BrowseAsync($"query={product.Name}")).Items.Single().CoverImageId.ShouldBe(order[0]);
    }

    [Fact]
    public async Task A_reorder_that_is_not_a_permutation_or_has_a_stale_version_is_refused()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        await admin.AddImageOkAsync(product.Id);
        var two = await admin.AddImageOkAsync(product.Id);

        var notAPermutation = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order",
            new { imageIds = new[] { two.ImageIds[0] }, version = two.Version }, Ct);
        var stale = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order",
            new { imageIds = Enumerable.Reverse(two.ImageIds).ToArray(), version = two.Version - 1 }, Ct);

        notAPermutation.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await notAPermutation.ProblemAsync()).Errors!.Keys.ShouldBe(["imageIds"]);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await stale.ProblemAsync()).Type.ShouldBe("product-version-conflict");
    }

    [Fact]
    public async Task Removing_an_image_leaves_the_rest()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        await admin.AddImageOkAsync(product.Id);
        var two = await admin.AddImageOkAsync(product.Id);

        var response = await admin.DeleteAsync($"/api/admin/products/{product.Id}/images/{two.ImageIds[0]}?version={two.Version}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        after.ImageIds.ShouldBe([two.ImageIds[1]]);
        (await admin.DeleteAsync($"/api/admin/products/{product.Id}/images/{Guid.NewGuid()}?version={after.Version}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Admin_image_routes_are_for_admins_only()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var withImage = await admin.AddImageOkAsync(product.Id);
        var image = withImage.ImageIds[0];

        foreach (var (client, expected) in new[] { (App.ClientFor(TestActor.Buyer()), HttpStatusCode.Forbidden), (App.Client, HttpStatusCode.Unauthorized) })
        {
            (await client.AddImageAsync(product.Id, Guid.NewGuid())).StatusCode.ShouldBe(expected);
            (await client.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order", new { imageIds = new[] { image }, version = withImage.Version }, Ct))
                .StatusCode.ShouldBe(expected);
            (await client.DeleteAsync($"/api/admin/products/{product.Id}/images/{image}?version={withImage.Version}", Ct)).StatusCode.ShouldBe(expected);
        }

        (await admin.ProductAsync(product.Id)).ImageIds.ShouldBe([image]);
    }
}
