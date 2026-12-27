using Vogen;

namespace MicroCommerce.Domain.Traffic;

/// <summary>Identifies a Product view.</summary>
[ValueObject<Guid>]
public readonly partial struct ProductViewId
{
    public static ProductViewId New() => From(Guid.CreateVersion7());
}
