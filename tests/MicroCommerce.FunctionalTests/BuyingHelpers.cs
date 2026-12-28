using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MicroCommerce.ApiService.Features.Buying.Payments;

namespace MicroCommerce.FunctionalTests;

public sealed record CartLineDto(
    Guid ProductId, int Quantity, string? ProductName, long? UnitPrice, long? LineTotal, string? CoverImageUrl, int? Availability, string? Reason);

public sealed record CartDto(List<CartLineDto> Lines, long ItemsTotal, long ShippingFee, long Total);

public sealed record DeliveryDto(string RecipientName, string Phone, string Street, string Ward, string Province);

public sealed record OrderLineDto(Guid ProductId, string ProductName, long UnitPrice, int Quantity);

public sealed record PaymentAttemptDto(Guid Id, string Status, DateTimeOffset StartedAt);

public sealed record RefundDto(Guid Id, long Amount, string Cause, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);

public sealed record OrderDto(
    Guid Id, string Status, DateTimeOffset PlacedAt, DateTimeOffset ExpiresAt, DateTimeOffset? PaidAt, DateTimeOffset? DeliveredAt, DeliveryDto DeliveryAddress,
    long ItemsTotal, long ShippingFee, long Total, List<OrderLineDto> Lines, List<PaymentAttemptDto> Attempts, List<RefundDto> Refunds);

public sealed record LineProblemDto(Guid ProductId, string Reason, int? Availability);

public static class BuyingHelpers
{
    public const long ShippingFee = 30_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static readonly DeliveryDto Delivery = new("Bea Buyer", "0901 234 567", "12 Lê Lợi", "Bến Thành", "Hồ Chí Minh");

    public static object OrderRequest(long expectedTotal, DeliveryDto? address = null) =>
        new { deliveryAddress = address ?? Delivery, expectedTotal };

    /// <summary>A Published Product.</summary>
    public static async Task<AdminProductDto> PublishedAsync(this HttpClient admin, long price = 120_000, int stock = 10) =>
        await admin.PublishAsync(await admin.CreateSimpleProductAsync(price: price, stock: stock));

    public static async Task<CartDto> CartAsync(this HttpClient buyer) => (await buyer.GetFromJsonAsync<CartDto>("/api/cart", Ct))!;

    public static Task<HttpResponseMessage> AddToCartAsync(this HttpClient buyer, Guid productId, int quantity = 1) =>
        buyer.PostAsJsonAsync("/api/cart/lines", new { productId, quantity }, Ct);

    public static async Task<CartDto> AddedToCartAsync(this HttpClient buyer, Guid productId, int quantity = 1)
    {
        var response = await buyer.AddToCartAsync(productId, quantity);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<CartDto>(Ct))!;
    }

    public static Task<HttpResponseMessage> PlaceAsync(this HttpClient buyer, long expectedTotal) =>
        buyer.PostAsJsonAsync("/api/orders", OrderRequest(expectedTotal), Ct);

    /// <summary>Places an Order from the Cart as it is now.</summary>
    public static async Task<OrderDto> PlacedAsync(this HttpClient buyer)
    {
        var response = await buyer.PlaceAsync((await buyer.CartAsync()).Total);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<OrderDto>(Ct))!;
    }

    public static async Task<OrderDto> OrderAsync(this HttpClient buyer, Guid id) =>
        (await buyer.GetFromJsonAsync<OrderDto>($"/api/orders/{id}", Ct))!;

    public static async Task<int> AvailabilityAsync(this HttpClient client, AdminProductDto product) =>
        (await client.GetFromJsonAsync<ProductDetailDto>($"/api/shop/products/{product.Id}", Ct))!.Availability;

    /// <summary>What the payment provider sends, signed with its key unless the test gives another.</summary>
    public static Task<HttpResponseMessage> ConfirmAsync(this ApiFixture app, PaymentConfirmation confirmation, string? key = null) =>
        app.ConfirmAsync(JsonSerializer.Serialize(confirmation, JsonSerializerOptions.Web), key);

    public static Task<HttpResponseMessage> ConfirmAsync(this ApiFixture app, string body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/confirmations") { Content = new StringContent(body) };
        request.Headers.Add(ConfirmationSignature.Header, ConfirmationSignature.Sign(body, key ?? ApiFixture.PaymentConfirmationKey));
        return app.Client.SendAsync(request, Ct);
    }

    public static async Task<List<LineProblemDto>> LineProblemsAsync(this HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty("lines").Deserialize<List<LineProblemDto>>(JsonSerializerOptions.Web)!;
    }
}
