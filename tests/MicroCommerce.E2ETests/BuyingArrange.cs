using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static MicroCommerce.E2ETests.CatalogArrange;

namespace MicroCommerce.E2ETests;

/// <summary>Arranges Carts and Checkouts through the published API, for tests about what happens next.</summary>
public static class BuyingArrange
{
    public sealed record PlacedCheckout(Guid Id, long Total);

    private sealed record Cart(long Total);

    public static async Task AddToCartAsync(
        this MarketplaceFixture fixture, string token, CreatedProduct product, int quantity, CancellationToken ct, params string[] optionValues)
    {
        var variantId = await fixture.VariantIdAsync(product, ct, optionValues);
        await fixture.SendAsync(HttpMethod.Post, "/api/cart/lines", token, new { variantId, quantity }, HttpStatusCode.OK, ct);
    }

    /// <summary>Places a Checkout of whatever the Account's Cart holds, at its current total.</summary>
    public static async Task<PlacedCheckout> PlaceCheckoutAsync(this MarketplaceFixture fixture, string token, CancellationToken ct)
    {
        var cart = await ReadAsync<Cart>(await fixture.SendAsync(HttpMethod.Get, "/api/cart", token, null, HttpStatusCode.OK, ct), ct);
        var response = await fixture.SendAsync(HttpMethod.Post, "/api/checkouts", token, new
        {
            deliveryAddress = new { recipientName = "Bea Buyer", phone = "0901234567", street = "12 Lê Lợi", ward = "Bến Thành", province = "Hồ Chí Minh" },
            expectedTotal = cart.Total,
        }, HttpStatusCode.Created, ct);
        return await ReadAsync<PlacedCheckout>(response, ct);
    }

    /// <summary>Buys <paramref name="quantity"/> of a Product that has a single Variant.</summary>
    public static async Task<PlacedCheckout> PlaceCheckoutAsync(
        this MarketplaceFixture fixture, string token, CreatedProduct product, int quantity, CancellationToken ct)
    {
        await fixture.AddToCartAsync(token, product, quantity, ct);
        return await fixture.PlaceCheckoutAsync(token, ct);
    }

    /// <summary>
    /// Ends a Checkout's payment window now instead of after 15 minutes, by signalling its workflow through
    /// Temporal's own web API. Everything after the wait is the real expiry.
    /// </summary>
    public static async Task EndPaymentWindowAsync(this MarketplaceFixture fixture, Guid checkoutId, CancellationToken ct)
    {
        const string ns = "/api/v1/namespaces/default";
        using var temporal = fixture.App.CreateHttpClient("temporal", "ui");

        // Temporal's web server only accepts a change that repeats the token of its CSRF cookie. It can set the
        // cookie more than once in an answer; as in a browser, the last one counts.
        using var read = await temporal.GetAsync(ns, ct);
        read.EnsureSuccessStatusCode();
        var cookie = read.Headers.GetValues("Set-Cookie").Last(c => c.StartsWith("_csrf=", StringComparison.Ordinal)).Split(';')[0];

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ns}/workflows/checkout-{checkoutId}/signal/PaymentWindowElapsed")
        {
            Content = JsonContent.Create(new { }),
        };
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("X-CSRF-TOKEN", cookie["_csrf=".Length..]);
        using var response = await temporal.SendAsync(request, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        (await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct))!;
}
