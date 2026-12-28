namespace MicroCommerce.ApiService.Features.Buying;

public sealed class BuyingOptions
{
    public const string Section = "Buying";

    /// <summary>How long a placed Order may stay Awaiting Payment.</summary>
    public TimeSpan PaymentWindow { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How much longer than the payment window a Reservation lasts by itself. It only matters when the
    /// workflow is late or never started, so stock is never sold twice in between.
    /// </summary>
    public TimeSpan ReservationGrace { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The Shipping Fee of every Order (042 FR-006).</summary>
    public long ShippingFee { get; init; } = 30_000;

    public bool IsValid => PaymentWindow > TimeSpan.Zero && ReservationGrace >= TimeSpan.Zero && ShippingFee is > 0 and <= Domain.SharedKernel.Money.MaxValue;
}
