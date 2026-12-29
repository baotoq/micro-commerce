using System.Net;
using System.Net.Http.Headers;

namespace MicroCommerce.IntegrationTests;

/// <summary>What the API gateway passes on, and to whom.</summary>
public class GatewayTests(AppHostFixture fixture)
{
    /// <summary>Another service than the right one would answer 404.</summary>
    [Theory]
    [InlineData("catalog", "/api/shop/categories", HttpStatusCode.OK)]
    [InlineData("catalog", "/api/admin/products", HttpStatusCode.Unauthorized)]
    [InlineData("catalog", "/api/admin/categories", HttpStatusCode.MethodNotAllowed)] // It only takes new ones there.
    [InlineData("cart", "/api/cart", HttpStatusCode.Unauthorized)]
    [InlineData("inventory", "/api/availability?productIds=5f0f7c1e-7f5c-4c39-8f6e-0d9b3f1c2a11", HttpStatusCode.OK)]
    [InlineData("inventory", "/api/admin/stock", HttpStatusCode.Unauthorized)]
    [InlineData("checkout", "/api/orders", HttpStatusCode.Unauthorized)]
    [InlineData("checkout", "/api/admin/orders", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/payments/5f0f7c1e-7f5c-4c39-8f6e-0d9b3f1c2a11", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/refunds", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "/api/simulated-provider/payments/not-an-id", HttpStatusCode.BadRequest)]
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
    public async Task A_path_of_no_service_is_not_found(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var gateway = await GatewayAsync(ct);

        using var response = await gateway.GetAsync(path, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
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

    private async Task<HttpClient> GatewayAsync(CancellationToken ct)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        return fixture.App.CreateHttpClient("gateway", "http");
    }
}
