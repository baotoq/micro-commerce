using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>What the API gateway passes on, and to whom.</summary>
public class GatewayTests(AppHostFixture fixture)
{
    /// <summary>Another service than the right one would answer 404.</summary>
    [Theory]
    [InlineData("catalog", "/api/catalog/shop/categories", HttpStatusCode.OK)]
    [InlineData("catalog", "/api/catalog/admin/products", HttpStatusCode.Unauthorized)]
    [InlineData("catalog", "/api/catalog/admin/categories", HttpStatusCode.MethodNotAllowed)] // It only takes new ones there.
    [InlineData("cart", "/api/cart", HttpStatusCode.Unauthorized)]
    [InlineData("inventory", "/api/inventory/availability?productIds=5f0f7c1e-7f5c-4c39-8f6e-0d9b3f1c2a11", HttpStatusCode.OK)]
    [InlineData("inventory", "/api/inventory/admin/stock", HttpStatusCode.Unauthorized)]
    [InlineData("checkout", "/api/checkout/orders", HttpStatusCode.Unauthorized)]
    [InlineData("checkout", "/api/checkout/admin/orders", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/payment/payments/5f0f7c1e-7f5c-4c39-8f6e-0d9b3f1c2a11", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/payment/refunds", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/payment/simulated-provider/payments/not-an-id", HttpStatusCode.BadRequest)]
    [InlineData("notifications", "/api/notifications", HttpStatusCode.Unauthorized)]
    [InlineData("media", "/api/images", HttpStatusCode.MethodNotAllowed)] // It only takes files there.
    public async Task Each_path_reaches_its_service(string service, string path, HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(service, ct);
        using var gateway = await GatewayAsync(ct);

        using var response = await gateway.GetAsync(path, ct);

        response.StatusCode.ShouldBe(expected);
    }

    [Theory]
    [InlineData("/api/shopping")]
    [InlineData("/api/health")]
    [InlineData("/api/shop/categories")] // It has to say which service.
    public async Task A_path_of_no_service_is_not_found(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var gateway = await GatewayAsync(ct);

        using var response = await gateway.GetAsync(path, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>Anyone may see the Categories, so Catalog itself doesn't look at the token: these answers are the gateway's.</summary>
    [Fact]
    public async Task A_token_that_is_sent_must_be_good()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("catalog", ct);
        var token = await fixture.BuyerTokenAsync(ct);
        var parts = token.Split('.');
        var claims = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("buyer", "admin", StringComparison.Ordinal);
        var changed = $"{parts[0]}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claims))}.{parts[2]}";

        (await CategoriesAsync(token, ct)).ShouldBe(HttpStatusCode.OK);
        (await CategoriesAsync(changed, ct)).ShouldBe(HttpStatusCode.Unauthorized);
        (await CategoriesAsync("not-a-token", ct)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>The gateway doesn't keep the token for itself: Cart needs it to know whose Cart it is.</summary>
    [Fact]
    public async Task A_good_token_reaches_the_service()
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await GetAsync("/api/cart", await fixture.BuyerTokenAsync(ct), ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>The web app shows the title of a problem.</summary>
    [Fact]
    public async Task A_refused_token_is_a_problem_like_that_of_a_service()
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await GetAsync("/api/catalog/shop/categories", "not-a-token", ct);

        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        response.Headers.WwwAuthenticate.ShouldHaveSingleItem().Scheme.ShouldBe("Bearer");
        (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("title").GetString().ShouldBe("Unauthorized");
    }

    /// <summary>Only searching is limited: who searched too often can still look around.</summary>
    [Theory]
    [InlineData("query=ao")]
    [InlineData("page=1&%71uery=ao")]
    public async Task Searching_too_often_is_refused_for_a_while(string search)
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("catalog", ct);

        await ShouldBeRefusedAfterAsync(60, () => new(HttpMethod.Get, $"/api/catalog/shop/products?{search}"), ct);

        using var gateway = await GatewayAsync(ct);
        using var list = await gateway.GetAsync("/api/catalog/shop/products", ct);
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>Each Account has a limit of its own.</summary>
    [Fact]
    public async Task Placing_Orders_too_often_is_refused_for_a_while()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("checkout", ct);

        await ShouldBeRefusedAfterAsync(10, Order(await fixture.BuyerTokenAsync(ct)), ct);

        using var gateway = await GatewayAsync(ct);
        using var other = await gateway.SendAsync(Order(await fixture.AdminTokenAsync(ct))(), ct);
        other.StatusCode.ShouldBe(HttpStatusCode.BadRequest); // It has no address, but it came through.

        static Func<HttpRequestMessage> Order(string token) => () => new(HttpMethod.Post, "/api/checkout/orders")
        {
            Content = JsonContent.Create(new { }),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
        };
    }

    /// <summary>Envoy ends an answer after 15 seconds, unless its route says otherwise.</summary>
    [Fact]
    public async Task The_live_stream_stays_open()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("notifications", ct);
        using var gateway = await GatewayAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/notifications/live");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await fixture.BuyerTokenAsync(ct));
        using var response = await gateway.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        var opened = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(opened) < TimeSpan.FromSeconds(16))
            (await reader.ReadLineAsync(ct)).ShouldNotBeNull("The gateway ended the stream."); // The service writes every 20 seconds.
    }

    /// <summary>Catalog closes a connection after 5 idle seconds. A request that Envoy sends on it just then would be lost.</summary>
    [Fact]
    public async Task No_request_is_lost_on_a_connection_that_a_service_closes()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("catalog", ct);
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        // Not the shop's test client: that one tries again after a 503.
        using var gateway = new HttpClient { BaseAddress = fixture.App.GetEndpoint("gateway", "http") };

        var answers = new List<HttpStatusCode>();
        await SendManyAsync();
        // Around the moment at which the connections of the last round end. Many at once, so that Envoy needs all of them.
        for (var idle = 4940; idle <= 5060; idle += 20)
        {
            await Task.Delay(idle, ct);
            answers.AddRange(await SendManyAsync());
        }

        answers.ShouldAllBe(status => status == HttpStatusCode.OK);

        Task<HttpStatusCode[]> SendManyAsync() => Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            using var response = await gateway.GetAsync("/api/catalog/shop/categories", ct);
            return response.StatusCode;
        }));
    }

    private async Task ShouldBeRefusedAfterAsync(int limit, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        // Not the shop's test client: that one waits and tries again after a 429.
        using var gateway = new HttpClient { BaseAddress = fixture.App.GetEndpoint("gateway", "http") };
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        // More than the limit, because the bucket fills up again in the meantime.
        for (var sent = 0; sent < 2 * limit; sent++)
        {
            using var response = await gateway.SendAsync(request(), ct);
            if (response.StatusCode != HttpStatusCode.TooManyRequests) continue;

            response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeGreaterThan(TimeSpan.Zero);
            (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("type").GetString().ShouldBe("too-many-requests");
            return;
        }

        Assert.Fail($"{2 * limit} requests came through.");
    }

    private async Task<HttpStatusCode> CategoriesAsync(string token, CancellationToken ct)
    {
        using var response = await GetAsync("/api/catalog/shop/categories", token, ct);
        return response.StatusCode;
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string token, CancellationToken ct)
    {
        using var gateway = await GatewayAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await gateway.SendAsync(request, ct);
    }

    private async Task<HttpClient> GatewayAsync(CancellationToken ct)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        return fixture.App.CreateHttpClient("gateway", "http");
    }
}
