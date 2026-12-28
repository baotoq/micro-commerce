using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.Marketplace;

/// <summary>The Shop that sells a Product.</summary>
public sealed record ShopSummary(Guid Id, string ShopName);

/// <summary>A Product in a Marketplace list: no stock, no weight, no Merchant internals.</summary>
public sealed record ProductCard(
    Guid Id, string Name, Guid CategoryId, long MinPrice, long MaxPrice, bool Available, string? CoverImageUrl, ShopSummary Shop);

public sealed record CategoryRef(Guid Id, string Name);

/// <summary>A Variant as Buyers see it: the price and Availability, never stock (FR-030).</summary>
public sealed record MarketplaceVariant(Guid Id, IReadOnlyList<string> OptionValues, long Price, int Availability);

public sealed record MarketplaceImage(Guid Id, string Url);

public sealed record MarketplaceOption(string Name, IReadOnlyList<string> Values);

public sealed record ProductDetail(
    Guid Id,
    string Name,
    string? Description,
    CategoryRef Category,
    IReadOnlyList<MarketplaceOption> Options,
    IReadOnlyList<MarketplaceVariant> Variants,
    IReadOnlyList<MarketplaceImage> Images,
    ShopSummary Shop);

/// <summary>A Shop page: never the Pickup Address (FR-031).</summary>
public sealed record ShopPageResponse(Guid Id, string ShopName, string? Description);

internal static class MarketplaceVariants
{
    public static async Task<IReadOnlyList<MarketplaceVariant>> MarketplaceVariantsAsync(
        this CatalogDbContext db, Product product, DateTimeOffset now, CancellationToken ct)
    {
        var reserved = await db.ReservedAsync(product, now, ct);
        return product.Variants
            .Select(v => new MarketplaceVariant(v.Id.Value, v.OptionValues, v.Price.Value, Availability.Of(v.Stock, reserved.GetValueOrDefault(v.Id))))
            .ToList();
    }
}

public static class MarketplaceUrls
{
    public static string Image(ProductId productId, ProductImageId imageId) =>
        $"/api/marketplace/products/{productId.Value}/images/{imageId.Value}";
}
