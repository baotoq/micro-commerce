using System.Reflection;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog.Data;

namespace MicroCommerce.UnitTests.Architecture;

/// <summary>
/// Each area owns its data (Principle II) and reads another's only through a contract that area publishes.
/// All areas share one assembly, so this checks constructor parameters, fields and properties.
/// </summary>
public class AreaBoundaryTests
{
    private static readonly Assembly Api = typeof(CatalogDbContext).Assembly;

    [Fact]
    public void Accounts_never_uses_the_catalog_context() =>
        Offenders("MicroCommerce.ApiService.Features.Accounts", typeof(CatalogDbContext)).ShouldBeEmpty();

    [Theory]
    [InlineData("Catalog", typeof(BuyingDbContext))]
    [InlineData("Accounts", typeof(BuyingDbContext))]
    [InlineData("Buying", typeof(CatalogDbContext))]
    public void Buying_shares_no_context_with_another_area(string area, Type context) =>
        Offenders($"MicroCommerce.ApiService.Features.{area}", context).ShouldBeEmpty();

    /// <summary>It stands in for another company, so it knows only the payment contract (009).</summary>
    [Theory]
    [InlineData(typeof(BuyingDbContext))]
    [InlineData(typeof(CatalogDbContext))]
    public void The_simulated_payment_provider_never_uses_the_shops_data(Type context) =>
        Offenders("MicroCommerce.ApiService.Features.SimulatedProvider", context).ShouldBeEmpty();

    private static List<string> Offenders(string area, Type forbidden)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        return Api.GetTypes()
            .Where(t => t.Namespace?.StartsWith(area, StringComparison.Ordinal) == true)
            .Where(t => t.GetConstructors(all).SelectMany(c => c.GetParameters()).Any(p => p.ParameterType == forbidden)
                || t.GetFields(all).Any(f => f.FieldType == forbidden)
                || t.GetProperties(all).Any(p => p.PropertyType == forbidden))
            .Select(t => t.FullName!)
            .ToList();
    }
}
