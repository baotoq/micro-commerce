using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Buying;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Data;

/// <summary>
/// The Buying area's data, in its own <c>buying</c> schema with its own migration history. No other
/// area reads these tables (Principle II).
/// </summary>
public class BuyingDbContext(DbContextOptions<BuyingDbContext> options) : DbContext(options)
{
    public const string Schema = "buying";

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<Checkout> Checkouts => Set<Checkout>();

    public DbSet<Voucher> Vouchers => Set<Voucher>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(BuyingDbContext).Assembly,
            t => t.Namespace?.StartsWith(typeof(BuyingDbContext).Namespace!, StringComparison.Ordinal) == true);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.RegisterAllInVogenEfCoreConverters();

    /// <summary>
    /// Keeps the migration history in this area's schema. Split queries, because a Checkout has two
    /// collections and one joined query would return every Merchant with every line.
    /// </summary>
    public static void ConfigureNpgsql(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", Schema).UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
}
