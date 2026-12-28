using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// The whole Catalog through the real AppHost: the seeded Admin signs in with Keycloak, creates a
/// Product in the starter Category tree, uploads an image to Media and publishes it;
/// an anonymous visitor then finds the Product and downloads its image (User Stories 1, 2, 3 and 5).
/// </summary>
public class CatalogSmokeTests(AppHostFixture fixture)
{
    /// <summary>8×8 pixels, all red.</summary>
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAEUlEQVR4nGO4o6GBFTEMLQkAe3tLAfuiUfAAAAAASUVORK5CYII=");

    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Created(Guid Id, int Version);

    private sealed record Uploaded(Guid Id);

    private sealed record Card(Guid Id, Guid? CoverImageId);

    private sealed record Page(List<Card> Items);

    [Fact]
    public async Task An_admin_lists_a_product_with_an_image_and_a_visitor_finds_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var api = fixture.ApiClient;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("media", ct);
        using var media = fixture.App.CreateHttpClient("media", "http");
        var bearer = new AuthenticationHeaderValue("Bearer", await fixture.AdminTokenAsync(ct));
        var name = $"Smoke mug {Guid.NewGuid():N}"[..20];

        var tree = (await api.GetFromJsonAsync<List<Node>>("/api/shop/categories", ct))!;
        var kitchen = tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id;

        var product = (await (await SendAsync(HttpMethod.Post, "/api/admin/products", new
        {
            name,
            description = "A mug for the smoke test",
            categoryId = kitchen,
            price = 120_000,
            stock = 5,
        }, HttpStatusCode.Created)).Content.ReadFromJsonAsync<Created>(ct))!;

        using var upload = new HttpRequestMessage(HttpMethod.Post, "/api/images") { Content = new ByteArrayContent(Png) };
        upload.Headers.Authorization = bearer;
        var uploaded = await media.SendAsync(upload, ct);
        uploaded.StatusCode.ShouldBe(HttpStatusCode.Created, await uploaded.Content.ReadAsStringAsync(ct));
        var imageId = (await uploaded.Content.ReadFromJsonAsync<Uploaded>(ct))!.Id;
        var withImage = (await (await SendAsync(HttpMethod.Post, $"/api/admin/products/{product.Id}/images", new { imageId }, HttpStatusCode.OK))
            .Content.ReadFromJsonAsync<Created>(ct))!;

        await SendAsync(HttpMethod.Post, $"/api/admin/products/{product.Id}/publish", new { version = withImage.Version }, HttpStatusCode.OK);

        // An anonymous visitor.
        var page = (await api.GetFromJsonAsync<Page>($"/api/shop/products?query={Uri.EscapeDataString(name)}", ct))!;
        var card = page.Items.ShouldHaveSingleItem();
        card.Id.ShouldBe(product.Id);
        card.CoverImageId.ShouldBe(imageId);
        var image = await media.GetAsync($"/api/images/{card.CoverImageId}/320", ct);
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.ShouldBe("image/webp");

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) };
            request.Headers.Authorization = bearer;
            var response = await api.SendAsync(request, ct);
            response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(ct));
            return response;
        }
    }
}
