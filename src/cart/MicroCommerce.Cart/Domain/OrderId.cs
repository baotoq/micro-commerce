using Vogen;

namespace MicroCommerce.Carts.Domain;

/// <summary>Identifies an Order. Checkout has the Order.</summary>
[ValueObject<Guid>]
public readonly partial struct OrderId
{
    public static OrderId New() => From(Guid.CreateVersion7());
}
