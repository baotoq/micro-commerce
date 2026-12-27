using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// A Checkout through the real AppHost expires on its own Temporal timer and gives its stock back, even
/// when the API restarts while it waits (008 User Story 3, SC-004). The fixture shortens the payment
/// window to a few seconds.
/// </summary>
public class CheckoutExpiryTests(AppHostFixture fixture)
{
    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Variant(Guid Id, int Availability);

    private sealed record Product(Guid Id, int Version, List<Variant> Variants);

    private sealed record Cart(long Total);

    private sealed record Checkout(Guid Id, string Status, DateTimeOffset ExpiresAt);

    [Fact]
    public async Task An_unpaid_checkout_expires_after_an_api_restart_and_its_stock_returns()
    {
        var ct = TestContext.Current.CancellationToken;
        // The seeded Platform Operator owns the Merchant here: CatalogSmokeTests opens the seeded merchant's.
        var api = fixture.ApiClient;
        var seller = await fixture.OperatorTokenAsync(ct);
        var buyer = await fixture.BuyerTokenAsync(ct);
        await SendAsync<JsonElement>(HttpMethod.Post, "/api/me/merchant", seller, new
        {
            shopName = $"Expiry Shop {Guid.NewGuid():N}"[..30],
            pickupAddress = new { street = "12 Le Loi", district = "District 1", province = "Ho Chi Minh City" },
        }, HttpStatusCode.Created);
        var tree = (await api.GetFromJsonAsync<List<Node>>("/api/marketplace/categories", ct))!;
        var product = await SendAsync<Product>(HttpMethod.Post, "/api/merchant/products", seller, new
        {
            name = "Expiring mug",
            categoryId = tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id,
            options = Array.Empty<object>(),
            variants = new[] { new { optionValues = Array.Empty<string>(), price = 120_000, stock = 1, weightGrams = 400 } },
        }, HttpStatusCode.Created);
        await SendAsync<Product>(HttpMethod.Post, $"/api/merchant/products/{product.Id}/publish", seller, new { version = product.Version }, HttpStatusCode.OK);

        var cart = await SendAsync<Cart>(HttpMethod.Post, "/api/cart/lines", buyer, new { variantId = product.Variants[0].Id, quantity = 1 }, HttpStatusCode.OK);
        var checkout = await SendAsync<Checkout>(HttpMethod.Post, "/api/checkouts", buyer, new
        {
            deliveryAddress = new { recipientName = "Bea Buyer", phone = "0901234567", street = "12 Lê Lợi", ward = "Bến Thành", province = "Hồ Chí Minh" },
            expectedTotal = cart.Total,
        }, HttpStatusCode.Created);
        checkout.Status.ShouldBe("AwaitingPayment");
        (await AvailabilityAsync()).ShouldBe(0);

        var restart = await fixture.App.ResourceCommands.ExecuteCommandAsync("apiservice", KnownResourceCommands.RestartCommand, ct);
        restart.Success.ShouldBeTrue(restart.Message);
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("apiservice", ct);
        api = fixture.ApiClient;

        var deadline = checkout.ExpiresAt + TimeSpan.FromSeconds(30);
        while (checkout.Status == "AwaitingPayment" || await AvailabilityAsync() == 0)
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The Checkout should expire within 30 seconds of its payment window.");
            await Task.Delay(250, ct);
            checkout = await SendAsync<Checkout>(HttpMethod.Get, $"/api/checkouts/{checkout.Id}", buyer, null, HttpStatusCode.OK);
        }

        checkout.Status.ShouldBe("Expired");
        (await AvailabilityAsync()).ShouldBe(1);

        async Task<int> AvailabilityAsync() =>
            (await api.GetFromJsonAsync<Product>($"/api/marketplace/products/{product.Id}", ct))!.Variants[0].Availability;

        async Task<T> SendAsync<T>(HttpMethod method, string url, string token, object? body, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await api.SendAsync(request, ct);
            response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(ct));
            return (await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct))!;
        }
    }
}
