using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

/// <summary>A Product in the shop's list: whether it can be bought, but not the stock.</summary>
public sealed record ProductCard(Guid Id, string Name, Guid CategoryId, long Price, bool Available, string? CoverImageUrl);

public sealed record CategoryRef(Guid Id, string Name);

public sealed record StorefrontImage(Guid Id, string Url);

/// <summary>A Product as Buyers see it: the price and Availability, never stock (041 FR-001).</summary>
public sealed record ProductDetail(
    Guid Id,
    string Name,
    string? Description,
    CategoryRef Category,
    long Price,
    int Availability,
    IReadOnlyList<StorefrontImage> Images);

public static class StorefrontUrls
{
    public static string Image(ProductId productId, ProductImageId imageId) =>
        $"/api/shop/products/{productId.Value}/images/{imageId.Value}";
}
