namespace MicroCommerce.Inventory.Tests;

public class InventoryFixture : ServiceFixture<Program>
{
    /// <summary>A client signed in as an Admin nobody else is.</summary>
    public HttpClient NewAdmin() => ClientFor(TestActor.Admin());
}
