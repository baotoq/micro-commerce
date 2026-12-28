using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.Carts.Tests;

public class CartFixture : ServiceFixture<Program>
{
    // Static: FastEndpoints makes a fixture instance per test class but caches one app.
    /// <summary>Stands in for the Catalog service.</summary>
    public static FakeCatalog Catalog { get; } = new();

    /// <summary>Stands in for the Inventory service.</summary>
    public static FakeInventory Inventory { get; } = new();

    protected override void ConfigureServices(IServiceCollection s)
    {
        base.ConfigureServices(s);
        s.AddSingleton<ICatalogClient>(Catalog);
        s.AddSingleton<IInventoryClient>(Inventory);
    }
}
