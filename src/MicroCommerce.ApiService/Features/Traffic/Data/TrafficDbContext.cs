using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Traffic;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Traffic.Data;

/// <summary>
/// The Traffic area's data, in its own <c>traffic</c> schema with its own migration history. No other
/// area reads these tables (Principle II). ClickHouse replicates them, and the figures are read there.
/// </summary>
public class TrafficDbContext(DbContextOptions<TrafficDbContext> options) : DbContext(options)
{
    public const string Schema = "traffic";

    public DbSet<ProductView> ProductViews => Set<ProductView>();

    public DbSet<ProductSearch> ProductSearches => Set<ProductSearch>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(TrafficDbContext).Assembly,
            t => t.Namespace?.StartsWith(typeof(TrafficDbContext).Namespace!, StringComparison.Ordinal) == true);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.RegisterAllInVogenEfCoreConverters();

    /// <summary>Keeps the migration history in this area's schema.</summary>
    public static void ConfigureNpgsql(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
}
