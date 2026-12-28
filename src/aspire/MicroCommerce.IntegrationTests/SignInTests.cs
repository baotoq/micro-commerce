using System.Net;
using System.Net.Http.Headers;

namespace MicroCommerce.IntegrationTests;

/// <summary>The services take a real Keycloak token of a seeded Account, and tell an Admin from a Buyer (FR-007 to FR-009).</summary>
public class SignInTests(AppHostFixture fixture)
{
    [Fact]
    public async Task Seeded_buyer_has_a_cart_but_cannot_read_the_stock()
    {
        var token = await fixture.BuyerTokenAsync(TestContext.Current.CancellationToken);

        (await CartAsync(token)).ShouldBe(HttpStatusCode.OK);
        (await StockAsync(token)).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Seeded_admin_reads_the_stock()
    {
        var token = await fixture.AdminTokenAsync(TestContext.Current.CancellationToken);

        (await StockAsync(token)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Without_a_token_neither_answers()
    {
        (await CartAsync(token: null)).ShouldBe(HttpStatusCode.Unauthorized);
        (await StockAsync(token: null)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    private Task<HttpStatusCode> CartAsync(string? token) => StatusAsync(fixture.CartClient, "/api/cart", token);

    private Task<HttpStatusCode> StockAsync(string? token) =>
        StatusAsync(fixture.InventoryClient, $"/api/admin/stock?productIds={Guid.NewGuid()}", token);

    private static async Task<HttpStatusCode> StatusAsync(HttpClient service, string url, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await service.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
