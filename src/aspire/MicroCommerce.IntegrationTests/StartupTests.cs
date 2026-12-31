using System.Net;

namespace MicroCommerce.IntegrationTests;

/// <summary>One command starts every resource, and each one reports healthy (FR-001 to FR-004).</summary>
public class StartupTests(AppHostFixture fixture)
{
    [Theory]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("temporal")]
    [InlineData("keycloak")]
    [InlineData("storage")]
    [InlineData("blobs")]
    [InlineData("web")]
    [InlineData("mailpit")]
    [InlineData("notifications-db")]
    [InlineData("notifications")]
    [InlineData("media")]
    [InlineData("catalog-db")]
    [InlineData("catalog")]
    [InlineData("inventory-db")]
    [InlineData("inventory")]
    [InlineData("cart-db")]
    [InlineData("cart")]
    [InlineData("payment-db")]
    [InlineData("payment")]
    [InlineData("checkout-db")]
    [InlineData("checkout")]
    [InlineData("gateway")]
    public async Task Resource_becomes_healthy(string resource)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMinutes(2));

        // A resource without a health check counts as healthy once it is running.
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(resource, cts.Token);
    }

    [Fact]
    public async Task The_gateway_serves_the_home_page_of_the_web_app()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("web", ct);
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("gateway", ct);
        using var web = fixture.App.CreateHttpClient("gateway", "http");

        var response = await web.GetAsync("/", ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await response.Content.ReadAsStringAsync(ct)).ShouldContain("<div id=\"root\">");
    }
}
