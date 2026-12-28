using MicroCommerce.ApiService.Features.Catalog.Categories;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>Shared steps of the Product endpoints.</summary>
internal static class ProductEndpointSupport
{
    public const string NotALeaf = "categoryId must be an existing Category without child Categories.";

    /// <summary>
    /// Saves after checking, under the target Category's row lock, that it exists and is a leaf
    /// (038 FR-001). Returns false, saving nothing, when it isn't.
    /// </summary>
    public static async Task<bool> SaveInLeafAsync(CatalogDbContext db, CategoryId categoryId, Action stage, CancellationToken ct)
    {
        var isLeaf = false;
        await CategoryRules.SaveWithCategoryLockedAsync(db, categoryId, async (category, token) =>
        {
            isLeaf = category is not null && !await CategoryRules.HasChildrenAsync(db, categoryId, token);
            if (isLeaf) stage();
        }, ct);
        return isLeaf;
    }

    /// <summary>Saves a change, or sends 409 product-version-conflict when a concurrent save won. Returns whether it saved.</summary>
    public static async Task<bool> TrySaveAsync(HttpContext http, CatalogDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await Problems.Conflict(Problems.ProductVersionConflict).ExecuteAsync(http);
            return false;
        }
    }
}
