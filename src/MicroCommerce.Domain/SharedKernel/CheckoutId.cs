using Vogen;

namespace MicroCommerce.Domain.SharedKernel;

/// <summary>
/// Identifies a Checkout. Shared by Buying, which owns the Checkout, and Catalog, whose Reservations
/// are held for one (008 plan R1).
/// </summary>
[ValueObject<Guid>]
public readonly partial struct CheckoutId
{
    public static CheckoutId New() => From(Guid.CreateVersion7());
}
