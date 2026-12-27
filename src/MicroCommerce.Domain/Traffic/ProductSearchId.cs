using Vogen;

namespace MicroCommerce.Domain.Traffic;

/// <summary>Identifies one submitted search.</summary>
[ValueObject<Guid>]
public readonly partial struct ProductSearchId
{
    public static ProductSearchId New() => From(Guid.CreateVersion7());
}
