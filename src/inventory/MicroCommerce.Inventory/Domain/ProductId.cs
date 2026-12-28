using Vogen;

namespace MicroCommerce.Inventory.Domain;

/// <summary>Identifies a Product. Catalog has the Product.</summary>
[ValueObject<Guid>]
public readonly partial struct ProductId
{
    public static ProductId New() => From(Guid.CreateVersion7());
}
