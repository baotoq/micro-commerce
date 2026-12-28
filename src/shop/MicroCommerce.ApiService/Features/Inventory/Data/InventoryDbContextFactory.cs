using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MicroCommerce.ApiService.Features.Inventory.Data;

/// <summary>Used by <c>dotnet ef</c> at design time, when Aspire hasn't injected a connection string.</summary>
public class InventoryDbContextFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql("Host=localhost;Database=micro-commerce-db", InventoryDbContext.ConfigureNpgsql)
            .Options;

        return new InventoryDbContext(options);
    }
}
