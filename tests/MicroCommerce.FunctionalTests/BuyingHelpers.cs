using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.FunctionalTests;

public sealed record CartLineDto(
    Guid VariantId, int Quantity, Guid? ProductId, string? ProductName, List<string> OptionValues, Guid? ShopId, string? ShopName,
    long? UnitPrice, long? LineTotal, string? CoverImageUrl, int? Availability, string? Reason);

public sealed record CartDto(List<CartLineDto> Lines, long ItemsTotal, long ShippingTotal, long Total);

public sealed record DeliveryDto(string RecipientName, string Phone, string Street, string Ward, string Province);

public sealed record OrderLineDto(Guid VariantId, Guid ProductId, string ProductName, List<string> OptionValues, long UnitPrice, int Quantity);

public sealed record CheckoutMerchantDto(Guid MerchantId, string ShopName, long Subtotal, string? VoucherCode, long Discount, long ShippingFee, List<OrderLineDto> Lines);

public sealed record PaymentAttemptDto(Guid Id, string Status, DateTimeOffset StartedAt);

public sealed record RefundDto(Guid Id, long Amount, string Cause, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);

public sealed record CheckoutDto(
    Guid Id, string Status, DateTimeOffset PlacedAt, DateTimeOffset ExpiresAt, DateTimeOffset? PaidAt, DeliveryDto DeliveryAddress,
    long ItemsTotal, long DiscountTotal, long ShippingTotal, long Total, List<CheckoutMerchantDto> Merchants, List<PaymentAttemptDto> Attempts, List<RefundDto> Refunds);

public sealed record LineProblemDto(Guid VariantId, string Reason, int? Availability);

public static class BuyingHelpers
{
    public const long ShippingFee = 30_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static readonly DeliveryDto Delivery = new("Bea Buyer", "0901 234 567", "12 Lê Lợi", "Bến Thành", "Hồ Chí Minh");

    public static object CheckoutRequest(long expectedTotal, DeliveryDto? address = null) =>
        new { deliveryAddress = address ?? Delivery, expectedTotal };

    /// <summary>A Published single-Variant Product.</summary>
    public static async Task<MerchantProductDto> PublishedAsync(this HttpClient merchant, long price = 120_000, int stock = 10) =>
        await merchant.PublishAsync(await merchant.CreateSimpleProductAsync(price: price, stock: stock));

    public static async Task<CartDto> CartAsync(this HttpClient buyer) => (await buyer.GetFromJsonAsync<CartDto>("/api/cart", Ct))!;

    public static Task<HttpResponseMessage> AddToCartAsync(this HttpClient buyer, Guid variantId, int quantity = 1) =>
        buyer.PostAsJsonAsync("/api/cart/lines", new { variantId, quantity }, Ct);

    public static async Task<CartDto> AddedToCartAsync(this HttpClient buyer, Guid variantId, int quantity = 1)
    {
        var response = await buyer.AddToCartAsync(variantId, quantity);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<CartDto>(Ct))!;
    }

    public static Task<HttpResponseMessage> PlaceAsync(this HttpClient buyer, long expectedTotal) =>
        buyer.PostAsJsonAsync("/api/checkouts", CheckoutRequest(expectedTotal), Ct);

    /// <summary>Places a Checkout from the Cart as it is now.</summary>
    public static async Task<CheckoutDto> PlacedAsync(this HttpClient buyer)
    {
        var response = await buyer.PlaceAsync((await buyer.CartAsync()).Total);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<CheckoutDto>(Ct))!;
    }

    public static async Task<CheckoutDto> CheckoutAsync(this HttpClient buyer, Guid id) =>
        (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{id}", Ct))!;

    public static async Task<int> AvailabilityAsync(this HttpClient client, MerchantProductDto product) =>
        (await client.GetFromJsonAsync<ProductDetailDto>($"/api/marketplace/products/{product.Id}", Ct))!.Variants.Single().Availability;

    public static async Task<List<LineProblemDto>> LineProblemsAsync(this HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty("lines").Deserialize<List<LineProblemDto>>(JsonSerializerOptions.Web)!;
    }
}
