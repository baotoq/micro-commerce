using System.Net;

namespace MicroCommerce.IntegrationTests;

/// <summary>What the API gateway passes on, and what it keeps out.</summary>
public class GatewayTests(AppHostFixture fixture)
{
    [Theory]
    [InlineData("/api/shop/categories", HttpStatusCode.OK)]
    [InlineData("/api/shopping", HttpStatusCode.NotFound)]
    [InlineData("/openapi.json", HttpStatusCode.NotFound)] // Catalog has it, but it isn't for everyone.
    public async Task Only_what_has_a_route_reaches_a_service(string path, HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        using var gateway = fixture.App.CreateHttpClient("gateway", "http");

        using var response = await gateway.GetAsync(path, ct);

        response.StatusCode.ShouldBe(expected);
    }
}
