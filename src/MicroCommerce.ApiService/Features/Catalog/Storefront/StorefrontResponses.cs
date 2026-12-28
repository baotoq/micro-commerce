namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

/// <summary>A Product in the shop's list: whether it can be bought, but not the stock.</summary>
public sealed record ProductCard(Guid Id, string Name, Guid CategoryId, long Price, bool Available, Guid? CoverImageId);

public sealed record CategoryRef(Guid Id, string Name);

/// <summary>A Product as Buyers see it: the price and Availability, never stock (041 FR-001).</summary>
/// <param name="ImageIds">Where Media keeps the images, the cover first.</param>
public sealed record ProductDetail(
    Guid Id,
    string Name,
    string? Description,
    CategoryRef Category,
    long Price,
    int Availability,
    IReadOnlyList<Guid> ImageIds);
