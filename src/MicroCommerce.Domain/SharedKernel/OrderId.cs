using Vogen;

namespace MicroCommerce.Domain.SharedKernel;

/// <summary>Identifies an Order. Shared by Buying, which owns the Order, and Catalog, whose Reservations are held for one.</summary>
[ValueObject<Guid>]
public readonly partial struct OrderId
{
    public static OrderId New() => From(Guid.CreateVersion7());
}
