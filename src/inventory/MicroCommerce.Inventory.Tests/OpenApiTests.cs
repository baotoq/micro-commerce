namespace MicroCommerce.Inventory.Tests;

/// <summary>What the web app calls is written down in openapi.yaml.</summary>
public class OpenApiTests(InventoryFixture App) : TestBase<InventoryFixture>
{
    [Fact]
    public Task The_file_describes_the_service() =>
        OpenApiFile.ShouldBeUpToDateAsync(App.Client, TestContext.Current.CancellationToken);
}
