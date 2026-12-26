using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>
/// The contract Catalog publishes so other areas (Traffic) learn about Products without touching
/// Catalog data (Principle II, 030 research R3).
/// </summary>
public interface IProductDirectory
{
    /// <summary>The Merchant that offers a Product, or null when Buyers can't see the Product.</summary>
    Task<MerchantId?> FindMerchantOfVisibleAsync(ProductId id, CancellationToken ct);

    /// <summary>Product names, whatever the Products' status.</summary>
    Task<IReadOnlyDictionary<ProductId, string>> GetNamesAsync(IReadOnlyCollection<ProductId> ids, CancellationToken ct);
}

internal sealed class EfProductDirectory(CatalogDbContext db) : IProductDirectory
{
    public Task<MerchantId?> FindMerchantOfVisibleAsync(ProductId id, CancellationToken ct) =>
        db.Products.AsNoTracking().VisibleToBuyers()
            .Where(p => p.Id == id)
            .Select(p => (MerchantId?)p.MerchantId)
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<ProductId, string>> GetNamesAsync(IReadOnlyCollection<ProductId> ids, CancellationToken ct) =>
        ids.Count == 0
            ? new Dictionary<ProductId, string>()
            : await db.Products.AsNoTracking()
                .Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.Name })
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
}
