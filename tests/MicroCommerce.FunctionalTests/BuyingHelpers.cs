using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests;

public sealed record CartLineDto(
    Guid ProductId, int Quantity, string? ProductName, long? UnitPrice, long? LineTotal, Guid? CoverImageId, int? Availability, string? Reason);

public sealed record CartDto(List<CartLineDto> Lines, long ItemsTotal, long ShippingFee, long Total);

public static class BuyingHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<CartDto> CartAsync(this HttpClient buyer) => (await buyer.GetFromJsonAsync<CartDto>("/api/cart", Ct))!;

    public static Task<HttpResponseMessage> AddToCartAsync(this HttpClient buyer, Guid productId, int quantity = 1) =>
        buyer.PostAsJsonAsync("/api/cart/lines", new { productId, quantity }, Ct);

    public static async Task<CartDto> AddedToCartAsync(this HttpClient buyer, Guid productId, int quantity = 1)
    {
        var response = await buyer.AddToCartAsync(productId, quantity);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<CartDto>(Ct))!;
    }
}
