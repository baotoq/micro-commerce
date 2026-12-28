using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>What the Buyer is about to buy: one Product as it is offered right now.</summary>
public sealed record PurchaseLine(ProductId ProductId, string ProductName, Money UnitPrice, int Quantity);

/// <summary>
/// One purchase of a Cart. The lines, Shipping Fee and Delivery Address are frozen when it is placed (042 FR-002). It stays
/// Awaiting Payment until a Payment Attempt succeeds or its payment window lapses. It owns its Payment Attempts and
/// Refunds, because "at most one attempt succeeds" and "Paid or Cancelled, never both" hold only if all of them change
/// together. Every such change bumps <see cref="Version"/>, the concurrency token.
/// </summary>
public sealed class Order : AggregateRoot<OrderId>
{
    private readonly List<OrderLine> _lines = [];
    private readonly List<PaymentAttempt> _attempts = [];
    private readonly List<Refund> _refunds = [];

    private Order()
    {
    }

    public AccountId AccountId { get; private init; }

    public OrderStatus Status { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset PlacedAt { get; private init; }

    /// <summary>When the payment window closes.</summary>
    public DateTimeOffset ExpiresAt { get; private init; }

    /// <summary>When an Admin marked it as Delivered; null until then.</summary>
    public DateTimeOffset? DeliveredAt { get; private set; }

    public DeliveryAddress DeliveryAddress { get; private init; } = null!;

    /// <summary>What the Order lines cost.</summary>
    public Money ItemsTotal { get; private init; }

    public Money ShippingFee { get; private init; }

    public Money Total { get; private init; }

    public IReadOnlyList<OrderLine> Lines => _lines;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<PaymentAttempt> Attempts => _attempts.OrderBy(a => a.StartedAt).ThenBy(a => a.Id.Value).ToList();

    /// <summary>Oldest first; at most one per Payment Attempt.</summary>
    public IReadOnlyList<Refund> Refunds => _refunds.OrderBy(r => r.RequestedAt).ThenBy(r => r.Id.Value).ToList();

    /// <summary>When the Payment that counted was received; null while nothing did.</summary>
    public DateTimeOffset? PaidAt => _attempts.Find(a => a.Status == PaymentAttemptStatus.Succeeded)?.ReceivedAt;

    public static Order Place(
        OrderId id,
        AccountId accountId,
        DeliveryAddress deliveryAddress,
        IReadOnlyList<PurchaseLine> lines,
        Money shippingFee,
        DateTimeOffset now,
        TimeSpan paymentWindow)
    {
        if (lines.Count == 0) throw new DomainRuleViolation("An Order needs at least one line");
        if (paymentWindow <= TimeSpan.Zero) throw new DomainRuleViolation("A payment window must be longer than zero");

        var itemsTotal = Sum(lines.Select(l => (decimal)l.UnitPrice.Value * l.Quantity));
        var order = new Order
        {
            Id = id,
            AccountId = accountId,
            Status = OrderStatus.AwaitingPayment,
            PlacedAt = now,
            ExpiresAt = now + paymentWindow,
            DeliveryAddress = deliveryAddress,
            ItemsTotal = itemsTotal,
            ShippingFee = shippingFee,
            Total = Sum([itemsTotal.Value, shippingFee.Value]),
        };
        order._lines.AddRange(lines.Select(l => new OrderLine(l)));
        return order;
    }

    /// <summary>Whether a Payment Attempt can be started: nothing was paid and the payment window is open.</summary>
    public bool CanBePaid(DateTimeOffset now) => Status == OrderStatus.AwaitingPayment && now < ExpiresAt;

    /// <summary>Starts a Payment Attempt. One that is still in progress is abandoned; the payment window stays as it is.</summary>
    public PaymentAttempt StartAttempt(PaymentAttemptId id, DateTimeOffset now)
    {
        if (!CanBePaid(now)) throw new DomainRuleViolation("Only an Order awaiting payment can be paid, and only until its payment window closes");
        AbandonAttempts();
        var attempt = new PaymentAttempt(id, now);
        _attempts.Add(attempt);
        Version++;
        return attempt;
    }

    /// <summary>
    /// The provider received <paramref name="amount"/> for an attempt. The first right amount within the payment
    /// window pays the Order, even from an attempt that was abandoned or reported as failed before. Any other
    /// money gets a Refund. Repeating it changes nothing.
    /// </summary>
    public void ConfirmAttempt(PaymentAttemptId id, Money amount, DateTimeOffset now)
    {
        var attempt = Attempt(id);
        if (attempt.ReceivedAmount is not null) return;

        // The expiry may be running late. The stock is only held a little longer, so the deadline decides.
        if (now >= ExpiresAt) Cancel();

        attempt.ReceivedAmount = amount;
        attempt.ReceivedAt = now;
        Version++;

        RefundCause? cause = Status switch
        {
            _ when amount != Total => RefundCause.WrongAmount,
            OrderStatus.Paid or OrderStatus.Delivered => RefundCause.AlreadyPaid,
            OrderStatus.Cancelled => RefundCause.OrderCancelled,
            _ => null,
        };
        if (cause is { } refunded)
        {
            if (attempt.Status == PaymentAttemptStatus.InProgress) attempt.Status = PaymentAttemptStatus.Failed;
            _refunds.Add(new Refund(RefundId.New(), id, amount, refunded, now));
            return;
        }

        attempt.Status = PaymentAttemptStatus.Succeeded;
        Status = OrderStatus.Paid;
        AbandonAttempts();
    }

    /// <summary>The provider declined an attempt. A confirmation or an abandonment that came first stands.</summary>
    public void FailAttempt(PaymentAttemptId id)
    {
        var attempt = Attempt(id);
        if (attempt.Status != PaymentAttemptStatus.InProgress) return;
        attempt.Status = PaymentAttemptStatus.Failed;
        Version++;
    }

    /// <summary>The provider accepted a Refund. Repeating it changes nothing.</summary>
    public void CompleteRefund(RefundId id, DateTimeOffset now)
    {
        var refund = _refunds.Find(r => r.Id == id) ?? throw new DomainRuleViolation("The Order has no such Refund");
        if (refund.CompletedAt is not null) return;
        refund.CompletedAt = now;
        Version++;
    }

    /// <summary>An Admin says that it reached the Buyer. Repeating it changes nothing.</summary>
    public void Deliver(DateTimeOffset now)
    {
        if (Status == OrderStatus.Delivered) return;
        if (Status != OrderStatus.Paid) throw new DomainRuleViolation("Only a Paid Order can be marked as Delivered");
        Status = OrderStatus.Delivered;
        DeliveredAt = now;
        Version++;
    }

    /// <summary>The payment window lapsed. Repeating it changes nothing, and an Order that was paid stays so.</summary>
    public void Cancel()
    {
        if (Status != OrderStatus.AwaitingPayment) return;
        Status = OrderStatus.Cancelled;
        AbandonAttempts();
        Version++;
    }

    private PaymentAttempt Attempt(PaymentAttemptId id) =>
        _attempts.Find(a => a.Id == id) ?? throw new DomainRuleViolation("The Order has no such Payment Attempt");

    private void AbandonAttempts()
    {
        foreach (var attempt in _attempts.Where(a => a.Status == PaymentAttemptStatus.InProgress)) attempt.Status = PaymentAttemptStatus.Abandoned;
    }

    private static Money Sum(IEnumerable<decimal> amounts)
    {
        var sum = amounts.Sum();
        return sum <= Money.MaxValue
            ? Money.From((long)sum)
            : throw new DomainRuleViolation($"An Order's total must be at most {Money.MaxValue}");
    }
}

/// <summary>Awaiting Payment → Paid → Delivered, or Awaiting Payment → Cancelled (042 FR-001).</summary>
public enum OrderStatus
{
    AwaitingPayment,
    Paid,
    Delivered,
    Cancelled,
}

/// <summary>One Product bought, with the name and price it had when the Order was placed.</summary>
public sealed class OrderLine
{
    private OrderLine()
    {
    }

    internal OrderLine(PurchaseLine line)
    {
        ProductId = line.ProductId;
        ProductName = line.ProductName;
        UnitPrice = line.UnitPrice;
        Quantity = line.Quantity;
    }

    public ProductId ProductId { get; private init; }

    public string ProductName { get; private init; } = null!;

    public Money UnitPrice { get; private init; }

    public int Quantity { get; private init; }
}
