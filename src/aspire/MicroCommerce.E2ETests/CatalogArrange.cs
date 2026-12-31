using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Arranges Catalog data as the seeded Admin through the published API, so the browser only acts and checks
/// (research R8). Request shapes follow the integration tests' CatalogSmokeTests. Tokens are never put in messages.
/// </summary>
public static class CatalogArrange
{
    private const string Description = "Created by the e2e suite";
    private static readonly string[] CatalogPaths = ["/api/shop", "/api/admin/products", "/api/admin/categories"];
    private static readonly string[] CheckoutPaths = ["/api/orders", "/api/admin/orders"];

    public sealed record CreatedProduct(Guid Id, int Version, string Name);

    public sealed record NewCategory(Guid Id, string Name);

    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Uploaded(Guid Id);

    private sealed record Versioned(Guid Id, int Version);

    private sealed record Counted(int Version);

    /// <summary>A Product that Buyers can see and buy.</summary>
    public static async Task<CreatedProduct> PublishedProductAsync(
        this ShopFixture fixture, string name, CancellationToken ct, long price = 120_000, int stock = 5, Guid? categoryId = null) =>
        await fixture.PublishAsync(await fixture.CreateProductAsync(name, ct, price, stock, categoryId), ct);

    /// <summary>What is on hand from now on, whatever it was.</summary>
    public static async Task SetStockAsync(this ShopFixture fixture, CreatedProduct product, int stock, CancellationToken ct)
    {
        var response = await fixture.SendAsAdminAsync(HttpMethod.Get, $"/api/admin/stock?productIds={product.Id}", null, HttpStatusCode.OK, ct);
        var current = (await response.Content.ReadFromJsonAsync<List<Counted>>(JsonSerializerOptions.Web, ct))!.Single();
        await fixture.SendAsAdminAsync(HttpMethod.Put, $"/api/admin/stock/{product.Id}", new { stock, version = current.Version }, HttpStatusCode.OK, ct);
    }

    /// <summary>
    /// A new top-level Category. A test that lists Products uses its own, so what other tests publish at the
    /// same time can't push them off the first page.
    /// </summary>
    public static async Task<NewCategory> CreateCategoryAsync(this ShopFixture fixture, string prefix, CancellationToken ct)
    {
        var name = TestRun.Unique(prefix);
        var response = await fixture.SendAsAdminAsync(HttpMethod.Post, "/api/admin/categories", new { name, parentId = (Guid?)null }, HttpStatusCode.Created, ct);
        return new NewCategory((await response.Content.ReadFromJsonAsync<Node>(JsonSerializerOptions.Web, ct))!.Id, name);
    }

    /// <summary>The starter tree's <c>Home › Kitchen</c> leaf.</summary>
    public static async Task<Guid> KitchenCategoryIdAsync(this ShopFixture fixture, CancellationToken ct)
    {
        var tree = (await fixture.CatalogClient.GetFromJsonAsync<List<Node>>("/api/shop/categories", ct))!;
        return tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id;
    }

    /// <summary>A Draft Product.</summary>
    public static async Task<CreatedProduct> CreateProductAsync(
        this ShopFixture fixture, string name, CancellationToken ct, long price = 120_000, int stock = 5, Guid? categoryId = null)
    {
        var response = await fixture.SendAsAdminAsync(HttpMethod.Post, "/api/admin/products",
            new { name, description = Description, categoryId = categoryId ?? await fixture.KitchenCategoryIdAsync(ct), price },
            HttpStatusCode.Created, ct);
        var created = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!;
        var product = new CreatedProduct(created.Id, created.Version, name);
        await fixture.SetStockAsync(product, stock, ct);
        return product;
    }

    public static async Task<CreatedProduct> UploadImageAsync(this ShopFixture fixture, CreatedProduct product, byte[] png, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/images") { Content = new ByteArrayContent(png) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await fixture.Accounts.TokenAsync(fixture.Accounts.Admin, ct));
        var response = await fixture.MediaClient.SendAsync(request, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        var imageId = (await response.Content.ReadFromJsonAsync<Uploaded>(ct))!.Id;

        return await ChangedAsync(product, await fixture.SendAsAdminAsync(
            HttpMethod.Post, $"/api/admin/products/{product.Id}/images", new { imageId }, HttpStatusCode.OK, ct), ct);
    }

    public static async Task<CreatedProduct> PublishAsync(this ShopFixture fixture, CreatedProduct product, CancellationToken ct) =>
        await ChangedAsync(product, await fixture.SendAsAdminAsync(
            HttpMethod.Post, $"/api/admin/products/{product.Id}/publish", new { version = product.Version }, HttpStatusCode.OK, ct), ct);

    public static async Task<CreatedProduct> UnpublishAsync(this ShopFixture fixture, CreatedProduct product, CancellationToken ct) =>
        await ChangedAsync(product, await fixture.SendAsAdminAsync(
            HttpMethod.Post, $"/api/admin/products/{product.Id}/unpublish", new { version = product.Version }, HttpStatusCode.OK, ct), ct);

    public static async Task<CreatedProduct> EditAsync(
        this ShopFixture fixture, CreatedProduct product, string name, long price, CancellationToken ct)
    {
        var response = await fixture.SendAsAdminAsync(HttpMethod.Put, $"/api/admin/products/{product.Id}", new
        {
            name,
            description = Description,
            categoryId = await fixture.KitchenCategoryIdAsync(ct),
            price,
            version = product.Version,
        }, HttpStatusCode.OK, ct);
        return await ChangedAsync(product with { Name = name }, response, ct);
    }

    internal static async Task<HttpResponseMessage> SendAsAdminAsync(
        this ShopFixture fixture, HttpMethod method, string url, object? body, HttpStatusCode expected, CancellationToken ct) =>
        await fixture.SendAsync(method, url, await fixture.Accounts.TokenAsync(fixture.Accounts.Admin, ct), body, expected, ct);

    internal static async Task<HttpResponseMessage> SendAsync(
        this ShopFixture fixture, HttpMethod method, string url, string token, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await fixture.ServiceOf(url).SendAsync(request, ct);
        response.StatusCode.ShouldBe(expected, $"{method} {url}: {await response.Content.ReadAsStringAsync(ct)}");
        return response;
    }

    /// <summary>Which service has this address. Here the services are called directly, not through the gateway.</summary>
    private static HttpClient ServiceOf(this ShopFixture fixture, string url)
    {
        if (CatalogPaths.Any(StartsUrl)) return fixture.CatalogClient;
        if (CheckoutPaths.Any(StartsUrl)) return fixture.CheckoutClient;
        return StartsUrl("/api/cart") ? fixture.CartClient : fixture.InventoryClient;

        bool StartsUrl(string path) => url.StartsWith(path, StringComparison.Ordinal);
    }

    private static async Task<CreatedProduct> ChangedAsync(CreatedProduct product, HttpResponseMessage response, CancellationToken ct) =>
        product with { Version = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!.Version };
}
