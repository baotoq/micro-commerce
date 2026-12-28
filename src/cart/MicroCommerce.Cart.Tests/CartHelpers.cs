using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.Carts.Tests;

public sealed record CartLineDto(
    Guid ProductId, int Quantity, string? ProductName, long? UnitPrice, long? LineTotal, Guid? CoverImageId, int? Availability, string? Reason);

public sealed record CartDto(List<CartLineDto> Lines, long ItemsTotal, long ShippingFee, long Total);

/// <summary>A Product that Buyers can see, as Catalog first knew it.</summary>
public sealed record TestProduct(Guid Id, string Name, long Price);

public static class CartHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A Product that Buyers can see, with this many units that can be bought.</summary>
    public static TestProduct Published(long price = 120_000, int stock = 10)
    {
        var id = Guid.NewGuid();
        var product = new TestProduct(id, $"Mug {id:N}", price);
        CartFixture.Catalog.Publish(id, product.Name, price);
        CartFixture.Inventory.Set(id, stock);
        return product;
    }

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
