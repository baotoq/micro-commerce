using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

public sealed record ProductQuery(string? Text, CategoryId? CategoryId, int Page, int PageSize);

/// <summary>One Product card's data.</summary>
public sealed record ProductCardRow(
    ProductId Id, string Name, CategoryId CategoryId, Money Price, bool Available, ProductImageId? CoverImageId);

/// <summary>What Buyers may see (038 FR-002). The rule is here, and only here.</summary>
public static class Visibility
{
    public static IQueryable<Product> VisibleToBuyers(this IQueryable<Product> products) =>
        products.Where(p => p.Status == ProductStatus.Published);
}

/// <summary>Product search. Behind an interface so a dedicated engine can replace Postgres later.</summary>
public interface IProductSearch
{
    Task<(IReadOnlyList<ProductCardRow> Rows, int TotalCount)> SearchAsync(ProductQuery query, CancellationToken ct);
}

/// <summary>
/// Postgres full-text search over Product name and description, with English stemming
/// (<c>websearch_to_tsquery</c>: every word must match), plus a Category filter that includes
/// descendants (038 FR-003).
/// </summary>
public sealed class PostgresProductSearch(CatalogDbContext db, TimeProvider timeProvider) : IProductSearch
{
    private const string Config = "english";

    public async Task<(IReadOnlyList<ProductCardRow> Rows, int TotalCount)> SearchAsync(ProductQuery query, CancellationToken ct)
    {
        var products = db.Products.AsNoTracking().VisibleToBuyers();

        if (query.CategoryId is { } categoryId)
        {
            var ids = await WithDescendantsAsync(categoryId, ct);
            products = products.Where(p => ids.Contains(p.CategoryId));
        }

        IOrderedQueryable<Product> ordered;
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var text = query.Text;
            products = products.Where(p =>
                EF.Property<NpgsqlTsVector>(p, ProductConfiguration.SearchVector).Matches(EF.Functions.WebSearchToTsQuery(Config, text)));
            ordered = products
                .OrderByDescending(p =>
                    EF.Property<NpgsqlTsVector>(p, ProductConfiguration.SearchVector).Rank(EF.Functions.WebSearchToTsQuery(Config, text)))
                .ThenByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id);
        }
        else
        {
            ordered = products.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id);
        }

        var active = db.Reservations.Where(Reservation.ActiveAt(timeProvider.GetUtcNow()));
        var total = await products.CountAsync(ct);
        var rows = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(p => new ProductCardRow(
                p.Id,
                p.Name,
                p.CategoryId,
                p.Price,
                // Availability: stock less active Reservations (041 FR-001).
                p.Stock > active.Where(r => r.ProductId == p.Id).Sum(r => r.Quantity),
                p.Images.Where(i => i.Position == 0).Select(i => (ProductImageId?)i.Id).FirstOrDefault()))
            .ToListAsync(ct);

        return (rows, total);
    }

    /// <summary>The Category and all its descendants. Admins keep the tree small, so it is walked in memory.</summary>
    private async Task<List<CategoryId>> WithDescendantsAsync(CategoryId root, CancellationToken ct)
    {
        var all = await db.Categories.AsNoTracking().ToListAsync(ct);
        if (all.All(c => c.Id != root)) return [];

        var children = all.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value);
        var result = new List<CategoryId>();
        var queue = new Queue<CategoryId>([root]);
        while (queue.TryDequeue(out var id))
        {
            result.Add(id);
            foreach (var child in children[id]) queue.Enqueue(child.Id);
        }

        return result;
    }
}
