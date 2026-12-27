using System.Linq.Expressions;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Catalog;

/// <summary>
/// Stock of a Variant held for a placed Checkout. It names its Variant by ID only, so a Merchant can
/// still edit a reserved Variant away. One past its deadline stops counting by itself (007 FR-005).
/// </summary>
public sealed class Reservation
{
    private Reservation()
    {
    }

    public CheckoutId CheckoutId { get; private init; }

    public VariantId VariantId { get; private init; }

    /// <summary>The Buyer's Account, which a Flash Sale's limit counts by.</summary>
    public AccountId AccountId { get; private init; }

    public int Quantity { get; private init; }

    /// <summary>The Flash Sale whose units this uses; null at the normal price.</summary>
    public FlashSaleId? FlashSaleId { get; private init; }

    public ReservationState State { get; private set; }

    /// <summary>When it stops counting even if nobody releases it.</summary>
    public DateTimeOffset HoldUntil { get; private init; }

    public static Reservation Hold(
        CheckoutId checkoutId, AccountId accountId, VariantId variantId, int quantity, FlashSaleId? flashSaleId, DateTimeOffset holdUntil)
    {
        if (quantity <= 0) throw new DomainRuleViolation("A Reservation needs a quantity above 0");
        return new Reservation
        {
            CheckoutId = checkoutId,
            AccountId = accountId,
            VariantId = variantId,
            FlashSaleId = flashSaleId,
            Quantity = quantity,
            State = ReservationState.Reserved,
            HoldUntil = holdUntil,
        };
    }

    /// <summary>Frees the stock. Changes nothing once the Reservation has ended (007 FR-009).</summary>
    public void Release()
    {
        if (State == ReservationState.Reserved) State = ReservationState.Released;
    }

    /// <summary>
    /// Its Checkout was Paid, so the units leave stock. True only the first time, so that they leave it once.
    /// It works past the deadline too: a payment made in time counts, however late it is handled.
    /// </summary>
    public bool Consume()
    {
        if (State != ReservationState.Reserved) return false;
        State = ReservationState.Consumed;
        return true;
    }

    /// <summary>The Reservations that count against Availability at <paramref name="now"/>.</summary>
    public static Expression<Func<Reservation, bool>> ActiveAt(DateTimeOffset now) =>
        r => r.State == ReservationState.Reserved && r.HoldUntil > now;

    /// <summary>
    /// The Reservations whose units count as sold at <paramref name="now"/>, which is what a Flash Sale counts:
    /// the active ones and those that were paid for (022 FR-011).
    /// </summary>
    public static Expression<Func<Reservation, bool>> SoldAt(DateTimeOffset now) =>
        r => r.State == ReservationState.Consumed || (r.State == ReservationState.Reserved && r.HoldUntil > now);
}

/// <summary>Reserved → Released, or Consumed once its Checkout is Paid.</summary>
public enum ReservationState
{
    Reserved,
    Released,
    Consumed,
}

public static class Availability
{
    /// <summary>Stock less what is reserved, never below 0: a Merchant can lower stock below what is held (007 FR-004).</summary>
    public static int Of(int stock, int reserved) => Math.Max(0, stock - reserved);
}
