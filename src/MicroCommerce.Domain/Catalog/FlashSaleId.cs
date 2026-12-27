using Vogen;

namespace MicroCommerce.Domain.Catalog;

/// <summary>Identifies a Flash Sale.</summary>
[ValueObject<Guid>]
public readonly partial struct FlashSaleId
{
    public static FlashSaleId New() => From(Guid.CreateVersion7());
}
