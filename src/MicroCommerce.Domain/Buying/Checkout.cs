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
/// Delivery Address are frozen when it is placed (008 FR-007). It stays Awaiting Payment until its payment
/// window lapses, then expires for good.
/// </summary>
public sealed class Checkout : AggregateRoot<CheckoutId>
{
    private readonly List<CheckoutMerchant> _merchants = [];
    private readonly List<OrderLine> _lines = [];

    private Checkout()
    {
    }

    public AccountId AccountId { get; private init; }

    public CheckoutStatus Status { get; private set; }

    public DateTimeOffset PlacedAt { get; private init; }

    public DateTimeOffset ExpiresAt { get; private init; }

    public DeliveryAddress DeliveryAddress { get; private init; } = null!;

    public Money ItemsTotal { get; private init; }

    public Money ShippingTotal { get; private init; }

    public Money Total { get; private init; }

    /// <summary>One group per Merchant; once Paid, each becomes that Merchant's Order.</summary>
    public IReadOnlyList<CheckoutMerchant> Merchants => _merchants;

    public IReadOnlyList<OrderLine> Lines => _lines;

    public static Checkout Place(
        CheckoutId id,
        AccountId accountId,
        DeliveryAddress deliveryAddress,
        IReadOnlyList<PurchaseLine> lines,
        Money shippingFeePerMerchant,
        DateTimeOffset now,
        TimeSpan paymentWindow)
    {
        if (lines.Count == 0) throw new DomainRuleViolation("A Checkout needs at least one line");
        if (paymentWindow <= TimeSpan.Zero) throw new DomainRuleViolation("A payment window must be longer than zero");

        var groups = lines.GroupBy(l => l.MerchantId)
            .Select(g => new CheckoutMerchant(
                g.Key, g.First().ShopName, Sum(g.Select(l => (decimal)l.UnitPrice.Value * l.Quantity)), shippingFeePerMerchant))
            .ToList();
        var itemsTotal = Sum(groups.Select(g => (decimal)g.Subtotal.Value));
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
            ShippingTotal = shippingTotal,
            Total = Sum([itemsTotal.Value, shippingTotal.Value]),
        };
        checkout._merchants.AddRange(groups);
        checkout._lines.AddRange(lines.Select(l => new OrderLine(l)));
        return checkout;
    }

    /// <summary>The payment window lapsed. Repeating it changes nothing (008 FR-011).</summary>
    public void Expire()
    {
        if (Status == CheckoutStatus.AwaitingPayment) Status = CheckoutStatus.Expired;
    }

    private static Money Sum(IEnumerable<decimal> amounts)
    {
        var sum = amounts.Sum();
        return sum <= Money.MaxValue
            ? Money.From((long)sum)
            : throw new DomainRuleViolation($"A Checkout's total must be at most {Money.MaxValue}");
    }
}

/// <summary>Awaiting Payment → Expired. Paid arrives with the Payment feature.</summary>
public enum CheckoutStatus
{
    AwaitingPayment,
    Expired,
}

/// <summary>One Merchant's part of a Checkout, with its own Shipping Fee (008 FR-009).</summary>
public sealed class CheckoutMerchant
{
    internal CheckoutMerchant(MerchantId merchantId, string shopName, Money subtotal, Money shippingFee)
    {
        MerchantId = merchantId;
        ShopName = shopName;
        Subtotal = subtotal;
        ShippingFee = shippingFee;
    }

    public MerchantId MerchantId { get; private init; }

    public string ShopName { get; private init; }

    public Money Subtotal { get; private init; }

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
