using Vogen;

namespace MicroCommerce.Carts.Domain;

/// <summary>Identifies a Product image. Media has the file.</summary>
[ValueObject<Guid>]
public readonly partial struct ProductImageId
{
    public static ProductImageId New() => From(Guid.CreateVersion7());
}
