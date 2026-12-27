using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>What a Voucher takes off: a fixed amount, or a percentage with an optional limit.</summary>
public sealed record VoucherDiscount
{
    public const int MaxPercent = 90;

    private VoucherDiscount(Money? amount, int? percent, Money? limit)
    {
        Amount = amount;
        Percent = percent;
        Limit = limit;
    }

    public Money? Amount { get; private init; }

    public int? Percent { get; private init; }

    /// <summary>The most a percentage takes off; null for no limit.</summary>
    public Money? Limit { get; private init; }

    public static VoucherDiscount OfAmount(Money amount) => new(amount, null, null);

    public static VoucherDiscount OfPercent(int percent, Money? limit) =>
        percent is >= 1 and <= MaxPercent
            ? new(null, percent, limit)
            : throw new DomainRuleViolation($"A Voucher takes off 1 to {MaxPercent} percent");

    /// <summary>What it takes off a Merchant's Order line total: rounded down, and never more than that total (022 FR-005).</summary>
    public long Of(long subtotal)
    {
        var discount = Percent is { } percent
            ? Math.Min((long)(subtotal * (decimal)percent / 100), Limit?.Value ?? long.MaxValue)
            : Amount!.Value.Value;
        return Math.Min(discount, subtotal);
    }
}

/// <summary>Everything a Merchant decides about a Voucher.</summary>
/// <param name="MinimumSpend">The least its Merchant's Order lines must add up to; null for no minimum.</param>
public sealed record VoucherTerms(
    VoucherCode Code,
    VoucherDiscount Discount,
    Money? MinimumSpend,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalUses,
    int UsesPerAccount);

/// <summary>How often a Voucher is used now, by everyone and by the Account asking.</summary>
public readonly record struct VoucherUses(int Total, int ByAccount);

/// <summary>
/// A Merchant's code for a discount on its part of a Checkout, paid for by the Merchant (022 FR-001). Its uses
/// are the Checkouts that carry it (<see cref="Checkout.CountsAsVoucherUse"/>), so an expired Checkout gives its
/// use back without this aggregate changing.
/// </summary>
public sealed class Voucher : AggregateRoot<VoucherId>
{
    public const int MaxUses = 1_000_000;

    private Voucher()
    {
    }

    public MerchantId MerchantId { get; private init; }

    public VoucherCode Code { get; private set; }

    public VoucherDiscount Discount { get; private set; } = null!;

    public Money? MinimumSpend { get; private set; }

    /// <summary>A whole second, like <see cref="EndsAt"/>.</summary>
    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public int TotalUses { get; private set; }

    public int UsesPerAccount { get; private set; }

    /// <summary>The concurrency token; every change bumps it.</summary>
    public int Version { get; private set; }

    public static Voucher Create(VoucherId id, MerchantId merchantId, VoucherTerms terms, DateTimeOffset now)
    {
        var voucher = new Voucher { Id = id, MerchantId = merchantId };
        voucher.Set(Checked(terms, now));
        return voucher;
    }

    /// <summary>Changes anything while nobody uses it. Once used, only an earlier end or more uses (022 FR-003).</summary>
    public void Change(VoucherTerms terms, int used, DateTimeOffset now)
    {
        if (used == 0)
        {
            Set(Checked(terms, now));
            return;
        }

        terms = InWholeSeconds(terms);
        var current = new VoucherTerms(Code, Discount, MinimumSpend, StartsAt, EndsAt, TotalUses, UsesPerAccount);
        if (terms with { EndsAt = EndsAt, TotalUses = TotalUses } != current || terms.EndsAt > EndsAt || terms.TotalUses < TotalUses)
            throw new DomainRuleViolation("A used Voucher can only end earlier or get more uses");
        if (terms.EndsAt <= StartsAt) throw new DomainRuleViolation("A Voucher must end after it starts");
        CheckUses(terms);
        Set(terms);
    }

    /// <summary>Ends it now. Checkouts already placed keep it. Repeating it changes nothing.</summary>
    public void End(DateTimeOffset now)
    {
        if (EndsAt <= now) return;
        EndsAt = WholeSecond(now);
        Version++;
    }

    public VoucherStatus StatusAt(DateTimeOffset now) =>
        now >= EndsAt ? VoucherStatus.Ended : now < StartsAt ? VoucherStatus.Scheduled : VoucherStatus.Running;

    /// <summary>Why it can't be used on Order lines that add up to <paramref name="subtotal"/>, or null when it can.</summary>
    public VoucherRefusal? RefusalFor(long subtotal, VoucherUses uses, DateTimeOffset now) => StatusAt(now) switch
    {
        VoucherStatus.Ended => VoucherRefusal.Ended,
        VoucherStatus.Scheduled => VoucherRefusal.NotStarted,
        // Before UsedUp: "someone else took the last one" would mislead whoever took it.
        _ when uses.ByAccount >= UsesPerAccount => VoucherRefusal.AlreadyUsed,
        _ when uses.Total >= TotalUses => VoucherRefusal.UsedUp,
        _ when subtotal == 0 || subtotal < MinimumSpend?.Value => VoucherRefusal.BelowMinimum,
        _ => null,
    };

    private void Set(VoucherTerms terms)
    {
        (Code, Discount, MinimumSpend) = (terms.Code, terms.Discount, terms.MinimumSpend);
        (StartsAt, EndsAt) = (terms.StartsAt, terms.EndsAt);
        (TotalUses, UsesPerAccount) = (terms.TotalUses, terms.UsesPerAccount);
        Version++;
    }

    private static VoucherTerms Checked(VoucherTerms terms, DateTimeOffset now)
    {
        terms = InWholeSeconds(terms);
        if (terms.EndsAt <= terms.StartsAt || terms.EndsAt <= now) throw new DomainRuleViolation("A Voucher must end after it starts, and in the future");
        CheckUses(terms);
        return terms;
    }

    private static void CheckUses(VoucherTerms terms)
    {
        if (terms.TotalUses is < 1 or > MaxUses || terms.UsesPerAccount is < 1 or > MaxUses)
            throw new DomainRuleViolation($"A Voucher needs 1 to {MaxUses} uses, in total and per Account");
    }

    // PostgreSQL keeps fewer digits than .NET, so finer times would differ from themselves once read back.
    private static VoucherTerms InWholeSeconds(VoucherTerms terms) =>
        terms with { StartsAt = WholeSecond(terms.StartsAt), EndsAt = WholeSecond(terms.EndsAt) };

    private static DateTimeOffset WholeSecond(DateTimeOffset time) => time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));
}

/// <summary>Scheduled → Running → Ended, by the clock.</summary>
public enum VoucherStatus
{
    Scheduled,
    Running,
    Ended,
}

/// <summary>Why a Voucher can't be used (022 User Story 1, scenario 2).</summary>
public enum VoucherRefusal
{
    /// <summary>The Merchant has no Voucher with that code.</summary>
    Unknown,
    NotStarted,
    Ended,
    UsedUp,

    /// <summary>The Account has no use of it left.</summary>
    AlreadyUsed,
    BelowMinimum,
}
