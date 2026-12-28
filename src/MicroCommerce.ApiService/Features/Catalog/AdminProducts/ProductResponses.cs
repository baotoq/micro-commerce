using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>A Product as an Admin sees it, stock included.</summary>
/// <param name="Reserved">How much of the stock active Reservations hold.</param>
/// <param name="ImageIds">Where Media keeps the images, the cover first.</param>
public sealed record AdminProductResponse(
    Guid Id,
    string Name,
    string? Description,
    Guid CategoryId,
    string Status,
    long Price,
    int Stock,
    int Reserved,
    IReadOnlyList<Guid> ImageIds,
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
        p.Images.Select(i => i.Id.Value).ToList(),
        p.CreatedAt,
        p.Version);
}

/// <summary>One row of the Admin's Product list.</summary>
public sealed record AdminProductSummary(
    Guid Id, string Name, Guid CategoryId, string Status, long Price, int Stock, Guid? CoverImageId, DateTimeOffset CreatedAt);
