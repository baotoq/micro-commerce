namespace MicroCommerce.Carts.Tests;

/// <summary>What the web app calls is written down in openapi.yaml.</summary>
public class OpenApiTests(CartFixture App) : TestBase<CartFixture>
{
    [Fact]
    public Task The_file_describes_the_service() =>
        OpenApiFile.ShouldBeUpToDateAsync(App.Client, TestContext.Current.CancellationToken);
}
