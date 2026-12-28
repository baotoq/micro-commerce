using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// The seeded Buyer buys one new Product, over the services' real HTTP APIs. Each call looks up where its service listens
/// now, because a service that comes back can have another port.
/// </summary>
public sealed class Purchase
{
    private readonly AppHostFixture _fixture;
    private readonly string _admin;
    private readonly string _buyer;
    private readonly CancellationToken _ct;
    private long _cartTotal;

    private Purchase(AppHostFixture fixture, string admin, string buyer, CancellationToken ct)
    {
        _fixture = fixture;
        _admin = admin;
        _buyer = buyer;
        _ct = ct;
    }

    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Product(Guid Id, int Version);

    private sealed record Attempt(Guid AttemptId);

    private sealed record CartLine(Guid ProductId, int Quantity);

    private sealed record Cart(long Total, List<CartLine> Lines);

    public sealed record StockLevel(int Stock, int Reserved);

    public sealed record Order(Guid Id, string Status, long Total, DateTimeOffset ExpiresAt);

    public sealed record Refund(long Amount, string Cause, DateTimeOffset? CompletedAt);

    public sealed record Payment(DateTimeOffset? PaidAt, List<Refund> Refunds);

    public Guid ProductId { get; private set; }

    /// <summary>The Order as it was placed.</summary>
    public Order Placed { get; private set; } = null!;

    public string BuyerToken => _buyer;

    /// <summary>A new Product with <paramref name="stock"/> units, one of which is in the Buyer's Cart.</summary>
    public static async Task<Purchase> BeginAsync(AppHostFixture fixture, int stock, CancellationToken ct)
    {
        var purchase = new Purchase(fixture, await fixture.AdminTokenAsync(ct), await fixture.BuyerTokenAsync(ct), ct);
        await purchase.FillCartAsync(stock);
        return purchase;
    }

    private async Task FillCartAsync(int stock)
    {
        var tree = (await SendAsync<List<Node>>("catalog", HttpMethod.Get, "/api/shop/categories", _buyer));
        var product = await SendAsync<Product>("catalog", HttpMethod.Post, "/api/admin/products", _admin, new
        {
            name = "Lucky mug",
            categoryId = tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id,
            price = 120_000,
        }, HttpStatusCode.Created);
        ProductId = product.Id;
        await SendAsync<Product>("catalog", HttpMethod.Post, $"/api/admin/products/{ProductId}/publish", _admin, new { version = product.Version });
        await SendAsync<StockLevel>("inventory", HttpMethod.Put, $"/api/admin/stock/{ProductId}", _admin, new { stock, version = 0 });
        _cartTotal = (await SendAsync<Cart>("cart", HttpMethod.Post, "/api/cart/lines", _buyer, new { productId = ProductId, quantity = 1 })).Total;
    }

    /// <summary>Places the Order. While a service that this needs is still away, the Buyer tries again for <paramref name="patience"/>.</summary>
    public async Task PlaceAsync(TimeSpan patience = default)
    {
        var response = await TryToPlaceAsync();
        await EventuallyAsync("an Order can be placed", patience, async () =>
        {
            if (response.StatusCode != HttpStatusCode.ServiceUnavailable) return true;
            response = await TryToPlaceAsync();
            return false;
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(_ct));
        Placed = (await response.Content.ReadFromJsonAsync<Order>(JsonSerializerOptions.Web, _ct))!;
        Placed.Status.ShouldBe("AwaitingPayment");
    }

    public Task<HttpResponseMessage> TryToPlaceAsync() => TrySendAsync("checkout", HttpMethod.Post, "/api/orders", _buyer, new
    {
        deliveryAddress = new { recipientName = "Bea Buyer", phone = "0901234567", street = "12 Lê Lợi", ward = "Bến Thành", province = "Hồ Chí Minh" },
        expectedTotal = _cartTotal,
    });

    /// <summary>The Buyer approves the payment. The provider tells Payment after <paramref name="confirmedAfter"/>.</summary>
    public async Task PayAsync(TimeSpan confirmedAfter = default, int confirmations = 1)
    {
        // The workflow tells Payment of the Order a moment after it was placed.
        await EventuallyAsync("Payment hears of the Order", TimeSpan.FromSeconds(20), async () =>
            (await TrySendAsync("payment", HttpMethod.Get, $"/api/payments/{Placed.Id}", _buyer)).StatusCode == HttpStatusCode.OK);
        var attempt = await SendAsync<Attempt>("payment", HttpMethod.Post, $"/api/payments/{Placed.Id}/attempts", _buyer, expected: HttpStatusCode.Created);
        var decided = await TrySendAsync("payment", HttpMethod.Post, $"/api/simulated-provider/payments/{attempt.AttemptId}/decision", _buyer,
            new { approve = true, delaySeconds = (int)confirmedAfter.TotalSeconds, times = confirmations });
        decided.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    public Task<Order> OrderAsync() => SendAsync<Order>("checkout", HttpMethod.Get, $"/api/orders/{Placed.Id}", _buyer);

    public Task<Payment> PaymentAsync() => SendAsync<Payment>("payment", HttpMethod.Get, $"/api/payments/{Placed.Id}", _buyer);

    public async Task<StockLevel> StockAsync() =>
        (await SendAsync<List<StockLevel>>("inventory", HttpMethod.Get, $"/api/admin/stock?productIds={ProductId}", _admin)).Single();

    /// <summary>How many units of the Product are in the Buyer's Cart.</summary>
    public async Task<int> InCartAsync() =>
        (await SendAsync<Cart>("cart", HttpMethod.Get, "/api/cart", _buyer)).Lines.Where(l => l.ProductId == ProductId).Sum(l => l.Quantity);

    public Task BecomesAsync(string status, TimeSpan within) =>
        EventuallyAsync($"the Order is {status}", within, async () => (await OrderAsync()).Status == status);

    public Task StockBecomesAsync(int stock, int reserved, TimeSpan within) =>
        EventuallyAsync($"{stock} units are on hand and {reserved} held", within, async () => await StockAsync() == new StockLevel(stock, reserved));

    /// <summary>Waits for one Refund of the whole amount, and that the provider took it.</summary>
    public async Task IsRefundedAsync(string cause)
    {
        await EventuallyAsync("the money goes back", TimeSpan.FromMinutes(1), async () => (await PaymentAsync()).Refunds.Any(r => r.CompletedAt is not null));
        var refund = (await PaymentAsync()).Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((Placed.Total, cause));
    }

    public async Task EventuallyAsync(string what, TimeSpan within, Func<Task<bool>> isSo)
    {
        var deadline = DateTimeOffset.UtcNow + within;
        while (!await isSo())
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, $"It should be so within {within.TotalSeconds} seconds: {what}.");
            await Task.Delay(250, _ct);
        }
    }

    private async Task<HttpResponseMessage> TrySendAsync(string service, HttpMethod method, string url, string token, object? body = null)
    {
        using var client = _fixture.App.CreateHttpClient(service, "http");
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        return await client.SendAsync(request, _ct);
    }

    private async Task<T> SendAsync<T>(
        string service, HttpMethod method, string url, string token, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await TrySendAsync(service, method, url, token, body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(_ct));
        return (await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, _ct))!;
    }
}
