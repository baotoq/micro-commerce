using MicroCommerce.Carts.Domain;

namespace MicroCommerce.Carts;

public sealed class CartOptions
{
    public const string Section = "Cart";

    /// <summary>The Shipping Fee that the Cart shows (042 FR-006). Checkout charges it, so both are told the same.</summary>
    public long ShippingFee { get; init; } = 30_000;

    public bool IsValid => ShippingFee is > 0 and <= Money.MaxValue;
}
