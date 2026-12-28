using System.Linq.Expressions;
using MicroCommerce.ServiceDefaults;

namespace MicroCommerce.Inventory.Domain;

/// <summary>
/// Stock of a Product held for a placed Order. One past its deadline stops counting by itself (041 FR-005).
/// </summary>
public sealed class Reservation
{
    private Reservation()
    {
    }

    public OrderId OrderId { get; private init; }

    public ProductId ProductId { get; private init; }

    public int Quantity { get; private init; }

    public ReservationState State { get; private set; }

    /// <summary>When it stops counting even if nobody releases it.</summary>
    public DateTimeOffset HoldUntil { get; private init; }

    public static Reservation Hold(OrderId orderId, ProductId productId, int quantity, DateTimeOffset holdUntil)
    {
        if (quantity <= 0) throw new DomainRuleViolationException("A Reservation needs a quantity above 0");
        return new Reservation
        {
            OrderId = orderId,
            ProductId = productId,
            Quantity = quantity,
            State = ReservationState.Reserved,
            HoldUntil = holdUntil,
        };
    }

    /// <summary>Frees the stock. Changes nothing once the Reservation has ended (041 FR-006).</summary>
    public void Release()
    {
        if (State == ReservationState.Reserved) State = ReservationState.Released;
    }

    /// <summary>
    /// Its Order was Paid, so the units leave stock. True only the first time, so that they leave it once.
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
}

/// <summary>Reserved → Released, or Consumed once its Order is Paid.</summary>
public enum ReservationState
{
    Reserved,
    Released,
    Consumed,
}

public static class Availability
{
    /// <summary>Stock less what is reserved, never below 0: an Admin can lower stock below what is held (041 FR-001).</summary>
    public static int Of(int stock, int reserved) => Math.Max(0, stock - reserved);
}
