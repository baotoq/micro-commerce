using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests;

public sealed record ProblemDto(int? Status, string? Type, string? Title, Dictionary<string, string[]>? Errors);

public sealed record AdminProductDto(
    Guid Id, string Name, string? Description, Guid CategoryId, string Status, long Price, int Stock, int Reserved,
    List<Guid> ImageIds, DateTimeOffset CreatedAt, int Version);

public sealed record AdminProductSummaryDto(
    Guid Id, string Name, Guid CategoryId, string Status, long Price, int Stock, Guid? CoverImageId, DateTimeOffset CreatedAt);

public sealed record PageDto<T>(List<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ProductCardDto(Guid Id, string Name, Guid CategoryId, long Price, bool Available, Guid? CoverImageId);

public sealed record CategoryRefDto(Guid Id, string Name);

public sealed record ProductDetailDto(
    Guid Id, string Name, string? Description, CategoryRefDto Category, long Price, int Availability, List<Guid> ImageIds);

public static class ProductHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static object ProductRequest(
        string name, Guid categoryId, string? description = "350 ml, dishwasher safe", long price = 120_000, int stock = 10) =>
        new { name, description, categoryId, price, stock };

    /// <summary>An edit of what was read, with only the given parts changed.</summary>
    public static object UpdateRequest(AdminProductDto read, string? name = null, Guid? categoryId = null, long? price = null, int? stock = null) => new
    {
        name = name ?? read.Name,
        description = read.Description,
        categoryId = categoryId ?? read.CategoryId,
        price = price ?? read.Price,
        stock = stock ?? read.Stock,
        version = read.Version,
    };

    /// <summary>A client signed in as an Admin nobody else is.</summary>
    public static HttpClient NewAdmin(this ApiFixture app) => app.ClientFor(TestActor.Admin());

    public static async Task<AdminProductDto> CreateProductAsync(this HttpClient admin, object request)
    {
        var response = await admin.PostAsJsonAsync("/api/admin/products", request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
    }

    /// <summary>A Product in the seeded Home › Kitchen.</summary>
    public static async Task<AdminProductDto> CreateSimpleProductAsync(this HttpClient admin, string? name = null, long price = 120_000, int stock = 10)
    {
        var kitchen = await CatalogTestData.SeededLeafCategoryAsync(admin);
        return await admin.CreateProductAsync(ProductRequest(name ?? CatalogTestData.Unique("Mug"), kitchen, price: price, stock: stock));
    }

    public static async Task<AdminProductDto> PublishAsync(this HttpClient admin, AdminProductDto product)
    {
        var response = await admin.PostAsJsonAsync($"/api/admin/products/{product.Id}/publish", new { version = product.Version }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
    }

    public static Task<HttpResponseMessage> AddImageAsync(this HttpClient client, Guid productId, Guid imageId) =>
        client.PostAsJsonAsync($"/api/admin/products/{productId}/images", new { imageId }, Ct);

    /// <summary>Adds an image, by default one that nothing else uses.</summary>
    public static async Task<AdminProductDto> AddImageOkAsync(this HttpClient admin, Guid productId, Guid? imageId = null)
    {
        var response = await admin.AddImageAsync(productId, imageId ?? Guid.NewGuid());
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<AdminProductDto>(Ct))!;
    }

    public static Task<HttpResponseMessage> EditAsync(this HttpClient admin, Guid id, object request) =>
        admin.PutAsJsonAsync($"/api/admin/products/{id}", request, Ct);

    public static async Task<AdminProductDto> ProductAsync(this HttpClient admin, Guid id) =>
        (await admin.GetFromJsonAsync<AdminProductDto>($"/api/admin/products/{id}", Ct))!;

    public static async Task<PageDto<ProductCardDto>> BrowseAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<PageDto<ProductCardDto>>($"/api/shop/products?{query}", Ct))!;

    public static async Task<ProblemDto> ProblemAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDto>(Ct))!;
}
