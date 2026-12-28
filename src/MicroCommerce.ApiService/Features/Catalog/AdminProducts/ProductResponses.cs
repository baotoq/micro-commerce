using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

public sealed record ImageRef(Guid Id, int Position, string Url);

/// <summary>A Product as an Admin sees it, stock included.</summary>
/// <param name="Reserved">How much of the stock active Reservations hold.</param>
public sealed record AdminProductResponse(
    Guid Id,
    string Name,
    string? Description,
    Guid CategoryId,
    string Status,
    long Price,
    int Stock,
    int Reserved,
    IReadOnlyList<ImageRef> Images,
    DateTimeOffset CreatedAt,
    int Version)
{
    public static AdminProductResponse From(Product p, int reserved) => new(
        p.Id.Value,
        p.Name,
        p.Description,
        p.CategoryId.Value,
        p.Status.ToString(),
        p.Price.Value,
        p.Stock,
        reserved,
        p.Images.Select(i => new ImageRef(i.Id.Value, i.Position, ImageUrl(p.Id, i.Id))).ToList(),
        p.CreatedAt,
        p.Version);

    /// <summary>Unlike the shop's own address, this one also serves the images of a Draft.</summary>
    public static string ImageUrl(ProductId productId, ProductImageId imageId) =>
        $"/api/admin/products/{productId.Value}/images/{imageId.Value}";
}

/// <summary>One row of the Admin's Product list.</summary>
public sealed record AdminProductSummary(
    Guid Id, string Name, Guid CategoryId, string Status, long Price, int Stock, string? CoverImageUrl, DateTimeOffset CreatedAt);
