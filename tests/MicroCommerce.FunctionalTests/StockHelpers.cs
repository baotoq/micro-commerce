using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests;

/// <summary>A Product that Buyers can see, as Catalog and Inventory first knew it.</summary>
public sealed record TestProduct(Guid Id, string Name, long Price, int Stock, int StockVersion);

public sealed record StockDto(Guid ProductId, int Stock, int Reserved, int Version);

public sealed record AvailabilityDto(Guid ProductId, int Availability);

public static class StockHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A Product that Buyers can see, with this many units on hand.</summary>
    public static async Task<TestProduct> PublishedAsync(this HttpClient admin, long price = 120_000, int stock = 10)
    {
        var id = Guid.NewGuid();
        var name = $"Mug {id:N}";
        ApiFixture.Catalog.Publish(id, name, price);
        var response = await admin.SetStockAsync(id, stock, version: 0);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return new TestProduct(id, name, price, stock, (await response.Content.ReadFromJsonAsync<StockDto>(Ct))!.Version);
    }

    public static Task<HttpResponseMessage> SetStockAsync(this HttpClient admin, Guid productId, int stock, int version) =>
        admin.PutAsJsonAsync($"/api/admin/stock/{productId}", new { stock, version }, Ct);

    public static async Task<StockDto> StockAsync(this HttpClient admin, Guid productId) =>
        (await admin.GetFromJsonAsync<List<StockDto>>($"/api/admin/stock?productIds={productId}", Ct))!.Single();

    public static async Task<int> AvailabilityAsync(this HttpClient client, TestProduct product) =>
        (await client.GetFromJsonAsync<List<AvailabilityDto>>($"/api/availability?productIds={product.Id}", Ct))!.Single().Availability;
}
