using System.Net;
using System.Text.Json.Nodes;

namespace MicroCommerce.Inventory.Tests;

/// <summary>Health checks and the OpenAPI document are served without a token (FR-003, FR-017).</summary>
public class InfrastructureEndpointsTests(InventoryFixture App) : TestBase<InventoryFixture>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Health_endpoints_are_anonymous(string path)
    {
        var response = await App.Client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenApi_document_is_served()
    {
        var document = await DocumentAsync();

        document["openapi"]!.GetValue<string>().ShouldStartWith("3.");
        var paths = document["paths"]!.AsObject().Select(p => p.Key).ToList();
        paths.ShouldNotBeEmpty();
        paths.ShouldAllBe(p => p.StartsWith("/api/"));
    }

    private async Task<JsonNode> DocumentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await App.Client.GetAsync("/openapi/v1.json", ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
    }
}
