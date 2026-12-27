using System.Linq.Expressions;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Catalog;

/// <summary>What a Merchant puts on sale: a Variant at its normal price now, the lower price and how many units.</summary>
public sealed record FlashSaleOfferSpec(VariantId VariantId, Money NormalPrice, Money Price, int Units);

/// <summary>
/// A lower price for some of one Merchant's Variants, for a set time and number of units (022 FR-008).
/// It starts and ends by the clock alone. The units sold are the Reservations made at its price, held or paid, so an
/// expired Checkout gives them back without this aggregate changing (022 FR-011).
/// </summary>
public sealed class FlashSale : AggregateRoot<FlashSaleId>
{
    public const int MaxOffers = 100;
    public const int MaxUnits = 1_000_000;
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(7);

    private readonly List<FlashSaleOffer> _offers = [];

    private FlashSale()
    {
    }

    public MerchantId MerchantId { get; private init; }

    public DateTimeOffset StartsAt { get; private init; }

    public DateTimeOffset EndsAt { get; private init; }

    /// <summary>The most units of each Variant one Account can buy at this price; null for no limit.</summary>
    public int? LimitPerAccount { get; private init; }

    public IReadOnlyList<FlashSaleOffer> Offers => _offers;

    public static FlashSale Schedule(
        FlashSaleId id,
        MerchantId merchantId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int? limitPerAccount,
        IReadOnlyList<FlashSaleOfferSpec> offers,
        DateTimeOffset now)
    {
        if (endsAt <= startsAt || endsAt <= now) throw new DomainRuleViolation("A Flash Sale must end after it starts, and in the future");
        if (endsAt - startsAt > MaxDuration) throw new DomainRuleViolation($"A Flash Sale can last at most {MaxDuration.Days} days");
        if (limitPerAccount <= 0) throw new DomainRuleViolation("A Flash Sale's limit per Account must be above 0");
        if (offers.Count is 0 or > MaxOffers) throw new DomainRuleViolation($"A Flash Sale needs 1 to {MaxOffers} Variants");
        if (offers.DistinctBy(o => o.VariantId).Count() != offers.Count) throw new DomainRuleViolation("A Flash Sale can list a Variant only once");
        if (offers.Any(o => o.Units is <= 0 or > MaxUnits)) throw new DomainRuleViolation($"A Flash Sale needs 1 to {MaxUnits} units of each Variant");
        if (offers.Any(o => o.Price.Value >= o.NormalPrice.Value))
            throw new DomainRuleViolation("A Flash Sale price must be below the Variant's normal price");

        var sale = new FlashSale
        {
            Id = id,
            MerchantId = merchantId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            LimitPerAccount = limitPerAccount,
        };
        sale._offers.AddRange(offers.Select(o => new FlashSaleOffer(o.VariantId, o.Price, o.Units)));
        return sale;
    }

    public FlashSaleStatus StatusAt(DateTimeOffset now) =>
        now < StartsAt ? FlashSaleStatus.Scheduled : now < EndsAt ? FlashSaleStatus.Running : FlashSaleStatus.Ended;

    public static Expression<Func<FlashSale, bool>> RunningAt(DateTimeOffset now) => s => s.StartsAt <= now && s.EndsAt > now;

    /// <summary>The Flash Sales that share a moment with the given time, whose Variants it can't use (022 FR-009).</summary>
    public static Expression<Func<FlashSale, bool>> Overlapping(DateTimeOffset startsAt, DateTimeOffset endsAt) =>
        s => s.StartsAt < endsAt && s.EndsAt > startsAt;
}

/// <summary>Scheduled → Running → Ended, by the clock.</summary>
public enum FlashSaleStatus
{
    Scheduled,
    Running,
    Ended,
}

/// <summary>One Variant in a Flash Sale.</summary>
public sealed class FlashSaleOffer
{
    internal FlashSaleOffer(VariantId variantId, Money price, int units)
    {
        VariantId = variantId;
        Price = price;
        Units = units;
    }

    public VariantId VariantId { get; private init; }

    public Money Price { get; private init; }

    public int Units { get; private init; }
}
