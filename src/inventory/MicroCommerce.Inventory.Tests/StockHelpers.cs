using System.Net;
using System.Net.Http.Json;
using Google.Protobuf.WellKnownTypes;
using MicroCommerce.Contracts.Inventory.V1;

namespace MicroCommerce.Inventory.Tests;

/// <summary>A Product as it was first counted.</summary>
public sealed record TestProduct(Guid Id, int StockVersion);

public sealed record StockDto(Guid ProductId, int Stock, int Reserved, int Version);

public sealed record AvailabilityDto(Guid ProductId, int Availability);

public static class StockHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A Product with this many units on hand.</summary>
    public static async Task<TestProduct> CountedAsync(this HttpClient admin, int stock = 10)
    {
        var id = Guid.NewGuid();
        var response = await admin.SetStockAsync(id, stock, version: 0);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return new TestProduct(id, (await response.Content.ReadFromJsonAsync<StockDto>(Ct))!.Version);
    }

    public static Task<HttpResponseMessage> SetStockAsync(this HttpClient admin, Guid productId, int stock, int version) =>
        admin.PutAsJsonAsync($"/api/admin/stock/{productId}", new { stock, version }, Ct);

    public static async Task<StockDto> StockAsync(this HttpClient admin, Guid productId) =>
        (await admin.GetFromJsonAsync<List<StockDto>>($"/api/admin/stock?productIds={productId}", Ct))!.Single();

    public static async Task<int> AvailabilityAsync(this HttpClient client, TestProduct product) =>
        (await client.GetFromJsonAsync<List<AvailabilityDto>>($"/api/availability?productIds={product.Id}", Ct))!.Single().Availability;

    /// <summary>What Checkout and Cart call.</summary>
    public static InventoryService.InventoryServiceClient Inventory(this InventoryFixture app) => new(app.CallsFromService());

    /// <summary>Asks to hold stock for an Order. Returns what is short.</summary>
    public static async Task<IReadOnlyList<Shortfall>> ReserveAsync(
        this InventoryFixture app, Guid orderId, TimeSpan holdFor, params (TestProduct Product, int Quantity)[] lines)
    {
        var request = new ReserveRequest { OrderId = orderId.ToString(), HoldUntil = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow + holdFor) };
        request.Lines.AddRange(lines.Select(l => new ReserveLine { ProductId = l.Product.Id.ToString(), Quantity = l.Quantity }));
        return (await app.Inventory().ReserveAsync(request, cancellationToken: Ct)).Shortfalls;
    }

    public static async Task ReservedAsync(this InventoryFixture app, Guid orderId, params (TestProduct Product, int Quantity)[] lines) =>
        (await app.ReserveAsync(orderId, TimeSpan.FromMinutes(5), lines)).ShouldBeEmpty();
}
