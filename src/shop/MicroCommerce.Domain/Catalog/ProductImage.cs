namespace MicroCommerce.Domain.Catalog;

/// <summary>
/// A picture of a Product at a position in its ordered images. Position 0 is the cover. The file itself is in Media, under
/// the same ID.
/// </summary>
public sealed class ProductImage
{
    private ProductImage()
    {
    }

    public ProductImageId Id { get; private init; }

    /// <summary>Dense, 0..n−1. Position 0 is the cover.</summary>
    public int Position { get; internal set; }

    internal static ProductImage Create(ProductImageId id, int position) => new() { Id = id, Position = position };
}
