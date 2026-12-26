using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MicroCommerce.ApiService.Features.Buying.Data;

/// <summary>Used by <c>dotnet ef</c> at design time, when Aspire hasn't injected a connection string.</summary>
public class BuyingDbContextFactory : IDesignTimeDbContextFactory<BuyingDbContext>
{
    public BuyingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<BuyingDbContext>()
            .UseNpgsql("Host=localhost;Database=micro-commerce-db", BuyingDbContext.ConfigureNpgsql)
            .Options;

        return new BuyingDbContext(options);
    }
}
