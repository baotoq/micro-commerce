using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MicroCommerce.ApiService.Features.Traffic.Data;

/// <summary>Used by <c>dotnet ef</c> at design time, when Aspire hasn't injected a connection string.</summary>
public class TrafficDbContextFactory : IDesignTimeDbContextFactory<TrafficDbContext>
{
    public TrafficDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TrafficDbContext>()
            .UseNpgsql("Host=localhost;Database=micro-commerce-db", TrafficDbContext.ConfigureNpgsql)
            .Options;

        return new TrafficDbContext(options);
    }
}
