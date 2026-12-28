using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed class BuyingOptions
{
    public const string Section = "Buying";

    /// <summary>The Shipping Fee that the Cart shows (042 FR-006). Checkout charges it, so both are told the same.</summary>
    public long ShippingFee { get; init; } = 30_000;

    public bool IsValid => ShippingFee is > 0 and <= Money.MaxValue;
}
