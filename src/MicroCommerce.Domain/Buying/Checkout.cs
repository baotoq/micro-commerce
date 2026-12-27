using System.Linq.Expressions;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>What the Buyer is about to buy: one Variant as it is offered right now.</summary>
public sealed record PurchaseLine(
    MerchantId MerchantId,
    string ShopName,
    ProductId ProductId,
    VariantId VariantId,
    string ProductName,
    IReadOnlyList<string> OptionValues,
    Money UnitPrice,
    int Quantity);

/// <summary>
/// A Buyer's single act of purchasing a Cart, grouped by Merchant. The lines, Shipping Fees and
/// Delivery Address are frozen when it is placed (008 FR-007). It stays Awaiting Payment until a Payment
/// Attempt succeeds or its payment window lapses. It owns its Payment Attempts and Refunds, because "at most
/// one attempt succeeds" and "Paid or Expired, never both" hold only if all of them change together (009 plan R1).
/// Every such change bumps <see cref="Version"/>, the concurrency token.
/// </summary>
public sealed class Checkout : AggregateRoot<CheckoutId>
{
    private readonly List<CheckoutMerchant> _merchants = [];
    private readonly List<OrderLine> _lines = [];
    private readonly List<PaymentAttempt> _attempts = [];
    private readonly List<Refund> _refunds = [];

    private Checkout()
    {
    }

    public AccountId AccountId { get; private init; }

    public CheckoutStatus Status { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset PlacedAt { get; private init; }

    public DateTimeOffset ExpiresAt { get; private init; }

    public DeliveryAddress DeliveryAddress { get; private init; } = null!;

    /// <summary>What the Order lines cost, before any Voucher.</summary>
    public Money ItemsTotal { get; private init; }

    /// <summary>What Vouchers take off; null when nothing.</summary>
    public Money? DiscountTotal { get; private init; }

    public Money ShippingTotal { get; private init; }

    public Money Total { get; private init; }

    /// <summary>One group per Merchant; once Paid, each becomes that Merchant's Order.</summary>
    public IReadOnlyList<CheckoutMerchant> Merchants => _merchants;

    public IReadOnlyList<OrderLine> Lines => _lines;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<PaymentAttempt> Attempts => _attempts.OrderBy(a => a.StartedAt).ThenBy(a => a.Id.Value).ToList();

    /// <summary>Oldest first; at most one per Payment Attempt.</summary>
    public IReadOnlyList<Refund> Refunds => _refunds.OrderBy(r => r.RequestedAt).ThenBy(r => r.Id.Value).ToList();

    /// <summary>When the Payment that counted was received; null while the Checkout isn't Paid.</summary>
    public DateTimeOffset? PaidAt => _attempts.Find(a => a.Status == PaymentAttemptStatus.Succeeded)?.ReceivedAt;

    public static Checkout Place(
        CheckoutId id,
        AccountId accountId,
        DeliveryAddress deliveryAddress,
        IReadOnlyList<PurchaseLine> lines,
        Money shippingFeePerMerchant,
        DateTimeOffset now,
        TimeSpan paymentWindow,
        IReadOnlyList<Voucher>? vouchers = null)
    {
        if (lines.Count == 0) throw new DomainRuleViolation("A Checkout needs at least one line");
        if (paymentWindow <= TimeSpan.Zero) throw new DomainRuleViolation("A payment window must be longer than zero");

        vouchers ??= [];
        if (vouchers.DistinctBy(v => v.MerchantId).Count() != vouchers.Count)
            throw new DomainRuleViolation("A Checkout can use at most one Voucher per Merchant");
        if (vouchers.Any(v => lines.All(l => l.MerchantId != v.MerchantId)))
            throw new DomainRuleViolation("A Voucher needs an Order line of its Merchant");

        var groups = lines.GroupBy(l => l.MerchantId)
            .Select(g => new CheckoutMerchant(
                g.Key, g.First().ShopName, Sum(g.Select(l => (decimal)l.UnitPrice.Value * l.Quantity)), shippingFeePerMerchant,
                vouchers.SingleOrDefault(v => v.MerchantId == g.Key)))
            .ToList();
        var itemsTotal = Sum(groups.Select(g => (decimal)g.Subtotal.Value));
        var discountTotal = groups.Sum(g => g.Discount?.Value ?? 0);
        var shippingTotal = Sum(groups.Select(g => (decimal)g.ShippingFee.Value));

        var checkout = new Checkout
        {
            Id = id,
            AccountId = accountId,
            Status = CheckoutStatus.AwaitingPayment,
            PlacedAt = now,
            ExpiresAt = now + paymentWindow,
            DeliveryAddress = deliveryAddress,
            ItemsTotal = itemsTotal,
            DiscountTotal = discountTotal > 0 ? Money.From(discountTotal) : null,
            ShippingTotal = shippingTotal,
            Total = Sum([itemsTotal.Value - discountTotal, shippingTotal.Value]),
        };
        checkout._merchants.AddRange(groups);
        checkout._lines.AddRange(lines.Select(l => new OrderLine(l)));
        return checkout;
    }

    /// <summary>Whether a Payment Attempt can be started: nothing was paid and the payment window is open (009 FR-001).</summary>
    public bool CanBePaid(DateTimeOffset now) => Status == CheckoutStatus.AwaitingPayment && now < ExpiresAt;

    /// <summary>Starts a Payment Attempt. One that is still in progress is abandoned; the payment window stays as it is.</summary>
    public PaymentAttempt StartAttempt(PaymentAttemptId id, DateTimeOffset now)
    {
        if (!CanBePaid(now)) throw new DomainRuleViolation("Only a Checkout awaiting payment can be paid, and only until its payment window closes");
        AbandonAttempts();
        var attempt = new PaymentAttempt(id, now);
        _attempts.Add(attempt);
        Version++;
        return attempt;
    }

    /// <summary>
    /// The provider received <paramref name="amount"/> for an attempt. The first right amount within the payment
    /// window pays the Checkout, even from an attempt that was abandoned or reported as failed before. Any other
    /// money gets a Refund. Repeating it changes nothing (009 FR-003, FR-007, FR-008).
    /// </summary>
    public void ConfirmAttempt(PaymentAttemptId id, Money amount, DateTimeOffset now)
    {
        var attempt = Attempt(id);
        if (attempt.ReceivedAmount is not null) return;

        // The expiry may be running late. The stock is only held a little longer, so the deadline decides.
        if (now >= ExpiresAt) Expire();

        attempt.ReceivedAmount = amount;
        attempt.ReceivedAt = now;
        Version++;

        RefundCause? cause = Status switch
        {
            _ when amount != Total => RefundCause.WrongAmount,
            CheckoutStatus.Paid => RefundCause.AlreadyPaid,
            CheckoutStatus.Expired => RefundCause.CheckoutExpired,
            _ => null,
        };
        if (cause is { } refunded)
        {
            if (attempt.Status == PaymentAttemptStatus.InProgress) attempt.Status = PaymentAttemptStatus.Failed;
            _refunds.Add(new Refund(RefundId.New(), id, amount, refunded, now));
            return;
        }

        attempt.Status = PaymentAttemptStatus.Succeeded;
        Status = CheckoutStatus.Paid;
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
        var refund = _refunds.Find(r => r.Id == id) ?? throw new DomainRuleViolation("The Checkout has no such Refund");
        if (refund.CompletedAt is not null) return;
        refund.CompletedAt = now;
        Version++;
    }

    /// <summary>The payment window lapsed. Repeating it changes nothing (008 FR-011), and a Paid Checkout stays Paid.</summary>
    public void Expire()
    {
        if (Status != CheckoutStatus.AwaitingPayment) return;
        Status = CheckoutStatus.Expired;
        AbandonAttempts();
        Version++;
    }

    private PaymentAttempt Attempt(PaymentAttemptId id) =>
        _attempts.Find(a => a.Id == id) ?? throw new DomainRuleViolation("The Checkout has no such Payment Attempt");

    private void AbandonAttempts()
    {
        foreach (var attempt in _attempts.Where(a => a.Status == PaymentAttemptStatus.InProgress)) attempt.Status = PaymentAttemptStatus.Abandoned;
    }

    /// <summary>A Checkout uses its Vouchers from placement until it expires (022 FR-007).</summary>
    public static Expression<Func<Checkout, bool>> CountsAsVoucherUse => c => c.Status != CheckoutStatus.Expired;

    private static Money Sum(IEnumerable<decimal> amounts)
    {
        var sum = amounts.Sum();
        return sum <= Money.MaxValue
            ? Money.From((long)sum)
            : throw new DomainRuleViolation($"A Checkout's total must be at most {Money.MaxValue}");
    }
}

/// <summary>Awaiting Payment → Paid or Expired. Both are final.</summary>
public enum CheckoutStatus
{
    AwaitingPayment,
    Paid,
    Expired,
}

/// <summary>One Merchant's part of a Checkout, with its own Shipping Fee (008 FR-009).</summary>
public sealed class CheckoutMerchant
{
    private CheckoutMerchant()
    {
    }

    internal CheckoutMerchant(MerchantId merchantId, string shopName, Money subtotal, Money shippingFee, Voucher? voucher)
    {
        MerchantId = merchantId;
        ShopName = shopName;
        Subtotal = subtotal;
        ShippingFee = shippingFee;
        if (voucher is null) return;

        (VoucherId, VoucherCode) = (voucher.Id, voucher.Code);
        if (voucher.Discount.Of(subtotal.Value) is > 0 and var discount) Discount = Money.From(discount);
    }

    public MerchantId MerchantId { get; private init; }

    public string ShopName { get; private init; } = null!;

    /// <summary>What its Order lines cost, before the Voucher.</summary>
    public Money Subtotal { get; private init; }

    /// <summary>What the Voucher takes off the Subtotal, never off the Shipping Fee; null when nothing (022 FR-013).</summary>
    public Money? Discount { get; private init; }

    public VoucherId? VoucherId { get; private init; }

    /// <summary>The Voucher's code at placement.</summary>
    public VoucherCode? VoucherCode { get; private init; }

    public Money ShippingFee { get; private init; }
}

/// <summary>One Variant bought, with the name, options and price it had at placement.</summary>
public sealed class OrderLine
{
    private OrderLine()
    {
    }

    internal OrderLine(PurchaseLine line)
    {
        MerchantId = line.MerchantId;
        ProductId = line.ProductId;
        VariantId = line.VariantId;
        ProductName = line.ProductName;
        OptionValues = [.. line.OptionValues];
        UnitPrice = line.UnitPrice;
        Quantity = line.Quantity;
    }

    public VariantId VariantId { get; private init; }

    public MerchantId MerchantId { get; private init; }

    public ProductId ProductId { get; private init; }

    public string ProductName { get; private init; } = null!;

    public List<string> OptionValues { get; private init; } = [];

    public Money UnitPrice { get; private init; }

    public int Quantity { get; private init; }
}
