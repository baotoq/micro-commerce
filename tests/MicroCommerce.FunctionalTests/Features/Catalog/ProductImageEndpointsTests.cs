using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Admins upload, reorder and remove Product images (038).</summary>
public class ProductImageEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Jpeg_png_and_webp_uploads_are_appended_in_order()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();

        await admin.UploadOkAsync(product.Id, TestImages.Jpeg());
        await admin.UploadOkAsync(product.Id, TestImages.Png());
        var withThree = await admin.UploadOkAsync(product.Id, TestImages.WebP());

        withThree.Images.Select(i => i.Position).ShouldBe([0, 1, 2]);
        withThree.Images[0].Url.ShouldBe($"/api/admin/products/{product.Id}/images/{withThree.Images[0].Id}");
        withThree.Version.ShouldBe(product.Version + 3);

        var image = await admin.GetAsync(withThree.Images[2].Url, Ct);
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.ShouldBe("image/webp");
        (await image.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(TestImages.WebP());
    }

    [Fact]
    public async Task Files_that_are_not_images_by_content_too_big_or_missing_are_refused_on_file()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();

        var text = await admin.UploadAsync(product.Id, TestImages.Text(), "x.jpg", "image/jpeg");
        var tooBig = await admin.UploadAsync(product.Id, TestImages.Png(5 * 1024 * 1024 + 1));
        using var empty = new MultipartFormDataContent { { new StringContent("nothing"), "other" } };
        var missing = await admin.PostAsync($"/api/admin/products/{product.Id}/images", empty, Ct);

        foreach (var response in new[] { text, tooBig, missing })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["file"]);
        }

        (await admin.ProductAsync(product.Id)).Images.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_tenth_image_is_refused_and_leaves_the_images_unchanged()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        for (var i = 0; i < 9; i++) await admin.UploadOkAsync(product.Id);

        var tenth = await admin.UploadAsync(product.Id, TestImages.Png());

        tenth.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await tenth.ProblemAsync()).Type.ShouldBe("image-limit-reached");
        (await admin.ProductAsync(product.Id)).Images.Count.ShouldBe(9);
    }

    [Fact]
    public async Task Of_two_parallel_uploads_at_eight_images_exactly_one_succeeds()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        for (var i = 0; i < 8; i++) await admin.UploadOkAsync(product.Id);

        var responses = await Task.WhenAll(admin.UploadAsync(product.Id, TestImages.Png()), admin.UploadAsync(product.Id, TestImages.Jpeg()));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
        (await admin.ProductAsync(product.Id)).Images.Count.ShouldBe(9);
    }

    [Fact]
    public async Task Reordering_changes_the_cover_buyers_see()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync(CatalogTestData.Unique("Vase"));
        await admin.UploadOkAsync(product.Id, TestImages.Jpeg());
        await admin.UploadOkAsync(product.Id, TestImages.Png());
        var three = await admin.UploadOkAsync(product.Id, TestImages.WebP());
        var ids = three.Images.Select(i => i.Id).ToList();

        var response = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order",
            new { imageIds = new[] { ids[2], ids[0], ids[1] }, version = three.Version }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var reordered = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        reordered.Images.Select(i => i.Id).ShouldBe([ids[2], ids[0], ids[1]]);
        await admin.PublishAsync(reordered);
        var detail = (await App.Client.GetFromJsonAsync<ProductDetailDto>($"/api/shop/products/{product.Id}", Ct))!;
        detail.Images.Select(i => i.Id).ShouldBe([ids[2], ids[0], ids[1]]);
        var card = (await App.Client.BrowseAsync($"query={product.Name}")).Items.Single();
        card.CoverImageUrl.ShouldBe($"/api/shop/products/{product.Id}/images/{ids[2]}");
    }

    [Fact]
    public async Task A_reorder_that_is_not_a_permutation_or_has_a_stale_version_is_refused()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        await admin.UploadOkAsync(product.Id);
        var two = await admin.UploadOkAsync(product.Id);

        var notAPermutation = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order",
            new { imageIds = new[] { two.Images[0].Id }, version = two.Version }, Ct);
        var stale = await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order",
            new { imageIds = two.Images.Select(i => i.Id).Reverse().ToArray(), version = two.Version - 1 }, Ct);

        notAPermutation.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await notAPermutation.ProblemAsync()).Errors!.Keys.ShouldBe(["imageIds"]);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await stale.ProblemAsync()).Type.ShouldBe("product-version-conflict");
    }

    [Fact]
    public async Task Removing_an_image_hides_it_and_renumbers_the_rest()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        await admin.UploadOkAsync(product.Id);
        var two = await admin.UploadOkAsync(product.Id);
        var removed = two.Images[0];

        var response = await admin.DeleteAsync($"/api/admin/products/{product.Id}/images/{removed.Id}?version={two.Version}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
        after.Images.ShouldHaveSingleItem().Position.ShouldBe(0);
        (await admin.GetAsync(removed.Url, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/admin/products/{product.Id}/images/{Guid.NewGuid()}?version={after.Version}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Images_buyers_see_revalidate_and_disappear_once_unpublished()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var withImage = await admin.UploadOkAsync(product.Id, TestImages.Jpeg());
        var url = $"/api/shop/products/{product.Id}/images/{withImage.Images[0].Id}";

        (await App.Client.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var published = await admin.PublishAsync(withImage);

        var image = await App.Client.GetAsync(url, Ct);
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        image.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        image.Headers.CacheControl!.NoCache.ShouldBeTrue();
        var etag = image.Headers.ETag.ShouldNotBeNull();

        using var revalidate = new HttpRequestMessage(HttpMethod.Get, url);
        revalidate.Headers.IfNoneMatch.Add(etag);
        (await App.Client.SendAsync(revalidate, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotModified);

        (await admin.PostAsJsonAsync($"/api/admin/products/{product.Id}/unpublish", new { version = published.Version }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await App.Client.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Admin_image_routes_are_for_admins_only()
    {
        var admin = App.NewAdmin();
        var product = await admin.CreateSimpleProductAsync();
        var withImage = await admin.UploadOkAsync(product.Id);
        var image = withImage.Images[0];

        var seen = await admin.GetAsync(image.Url, Ct);
        seen.StatusCode.ShouldBe(HttpStatusCode.OK);
        seen.Headers.CacheControl!.Private.ShouldBeTrue();

        foreach (var (client, expected) in new[] { (App.ClientFor(TestActor.Buyer()), HttpStatusCode.Forbidden), (App.Client, HttpStatusCode.Unauthorized) })
        {
            (await client.GetAsync(image.Url, Ct)).StatusCode.ShouldBe(expected);
            (await client.UploadAsync(product.Id, TestImages.Png())).StatusCode.ShouldBe(expected);
            (await client.PutAsJsonAsync($"/api/admin/products/{product.Id}/images/order", new { imageIds = new[] { image.Id }, version = withImage.Version }, Ct))
                .StatusCode.ShouldBe(expected);
            (await client.DeleteAsync($"/api/admin/products/{product.Id}/images/{image.Id}?version={withImage.Version}", Ct)).StatusCode.ShouldBe(expected);
        }

        (await admin.ProductAsync(product.Id)).Images.ShouldHaveSingleItem();
    }
}
