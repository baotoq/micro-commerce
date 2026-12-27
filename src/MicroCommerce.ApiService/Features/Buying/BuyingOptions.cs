namespace MicroCommerce.ApiService.Features.Buying;

public sealed class BuyingOptions
{
    public const string Section = "Buying";

    /// <summary>How long a placed Checkout may stay Awaiting Payment (008 FR-010).</summary>
    public TimeSpan PaymentWindow { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How much longer than the payment window a Reservation lasts by itself. It only matters when the
    /// workflow is late or never started, so stock is never sold twice in between.
    /// </summary>
    public TimeSpan ReservationGrace { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The flat Shipping Fee per Merchant, until a Carrier quotes one (008 FR-009).</summary>
    public long ShippingFee { get; init; } = 30_000;

    public bool IsValid => PaymentWindow > TimeSpan.Zero && ReservationGrace >= TimeSpan.Zero && ShippingFee is > 0 and <= Domain.Catalog.Money.MaxValue;
}
