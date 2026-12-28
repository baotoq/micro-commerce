using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>What the Buyer is about to buy: one Product as it is offered right now.</summary>
public sealed record PurchaseLine(ProductId ProductId, string ProductName, Money UnitPrice, int Quantity);

/// <summary>
/// One purchase of a Cart. The lines, Shipping Fee and Delivery Address are frozen when it is placed (042 FR-002). It stays
/// Awaiting Payment until Payment says that it was paid or its payment window lapses. Every change bumps
/// <see cref="Version"/>, the concurrency token, so it is never both Paid and Cancelled.
/// </summary>
public sealed class Order : AggregateRoot<OrderId>
{
    private readonly List<OrderLine> _lines = [];

    private Order()
    {
    }

    public AccountId AccountId { get; private init; }

    public OrderStatus Status { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset PlacedAt { get; private init; }

    /// <summary>When the payment window closes.</summary>
    public DateTimeOffset ExpiresAt { get; private init; }

    /// <summary>When the money arrived; null while it didn't.</summary>
    public DateTimeOffset? PaidAt { get; private set; }

    /// <summary>When an Admin marked it as Delivered; null until then.</summary>
    public DateTimeOffset? DeliveredAt { get; private set; }

    public DeliveryAddress DeliveryAddress { get; private init; } = null!;

    /// <summary>What the Order lines cost.</summary>
    public Money ItemsTotal { get; private init; }

    public Money ShippingFee { get; private init; }

    public Money Total { get; private init; }

    public IReadOnlyList<OrderLine> Lines => _lines;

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

    /// <summary>
    /// The money arrived. Repeating it changes nothing. Returns false when the Order is Cancelled, which it stays: the money
    /// has to go back.
    /// </summary>
    public bool Pay(DateTimeOffset paidAt)
    {
        if (Status != OrderStatus.AwaitingPayment) return Status != OrderStatus.Cancelled;
        Status = OrderStatus.Paid;
        PaidAt = paidAt;
        Version++;
        return true;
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
        Version++;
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
    /// <summary>The longest name that Catalog lets a Product have (038).</summary>
    public const int MaxProductNameLength = 200;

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
