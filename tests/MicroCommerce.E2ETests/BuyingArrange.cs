using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.E2ETests;

/// <summary>Arranges a placed Checkout through the published API, for journeys that start after placing it.</summary>
public static class BuyingArrange
{
    public sealed record PlacedCheckout(Guid Id, long Total);

    private sealed record Variant(Guid Id);

    private sealed record Product(List<Variant> Variants);

    private sealed record Cart(long Total);

    /// <summary>Buys <paramref name="quantity"/> of a Product that has a single Variant.</summary>
    public static async Task<PlacedCheckout> PlaceCheckoutAsync(
        this MarketplaceFixture fixture, string buyerToken, CatalogArrange.CreatedProduct product, int quantity, CancellationToken ct)
    {
        var listed = (await fixture.ApiClient.GetFromJsonAsync<Product>($"/api/marketplace/products/{product.Id}", ct))!;
        var cart = await PostAsync<Cart>("/api/cart/lines", new { variantId = listed.Variants.Single().Id, quantity }, HttpStatusCode.OK);
        return await PostAsync<PlacedCheckout>("/api/checkouts", new
        {
            deliveryAddress = new { recipientName = "Bea Buyer", phone = "0901234567", street = "12 Lê Lợi", ward = "Bến Thành", province = "Hồ Chí Minh" },
            expectedTotal = cart.Total,
        }, HttpStatusCode.Created);

        async Task<T> PostAsync<T>(string url, object body, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
            var response = await fixture.ApiClient.SendAsync(request, ct);
            response.StatusCode.ShouldBe(expected, $"POST {url}: {await response.Content.ReadAsStringAsync(ct)}");
            return (await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct))!;
        }
    }
}
