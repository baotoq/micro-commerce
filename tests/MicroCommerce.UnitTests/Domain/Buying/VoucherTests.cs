using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Buying;

public class VoucherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private static readonly VoucherTerms Terms = new(
        VoucherCode.From("TET2027"), VoucherDiscount.OfPercent(10, Money.From(50_000)), Money.From(200_000), Now, Now.AddDays(1), 10, 1);

    [Theory]
    [InlineData("tet2027", "TET2027")]
    [InlineData(" Sale ", "SALE")]
    public void A_code_ignores_letter_case_and_outer_spaces(string typed, string code) => VoucherCode.From(typed).Value.ShouldBe(code);

    [Theory]
    [InlineData("ABC")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")]
    [InlineData("TẾT2027")]
    [InlineData("TET 2027")]
    [InlineData("TET-2027")]
    public void A_code_is_4_to_20_letters_and_digits(string code) => Should.Throw<DomainRuleViolation>(() => VoucherCode.From(code));

    [Theory]
    [InlineData(300_000, 30_000)]
    [InlineData(900_000, 50_000)]
    [InlineData(99, 9)]
    [InlineData(9, 0)]
    public void A_percentage_is_rounded_down_and_limited(long subtotal, long discount) => Terms.Discount.Of(subtotal).ShouldBe(discount);

    [Fact]
    public void A_percentage_of_the_largest_amount_is_exact() =>
        VoucherDiscount.OfPercent(90, null).Of(Money.MaxValue).ShouldBe(8_106_479_329_266_891);

    [Fact]
    public void An_amount_never_takes_off_more_than_the_order_lines_cost()
    {
        var discount = VoucherDiscount.OfAmount(Money.From(50_000));

        discount.Of(200_000).ShouldBe(50_000);
        discount.Of(20_000).ShouldBe(20_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(91)]
    public void A_percentage_is_1_to_90(int percent) => Should.Throw<DomainRuleViolation>(() => VoucherDiscount.OfPercent(percent, null));

    [Fact]
    public void Starts_and_ends_by_the_clock_alone()
    {
        var voucher = Create(Terms with { StartsAt = Now.AddHours(1), EndsAt = Now.AddHours(2) });

        voucher.StatusAt(Now).ShouldBe(VoucherStatus.Scheduled);
        voucher.StatusAt(Now.AddHours(1)).ShouldBe(VoucherStatus.Running);
        voucher.StatusAt(Now.AddHours(2)).ShouldBe(VoucherStatus.Ended);
        voucher.RefusalFor(200_000, default, Now).ShouldBe(VoucherRefusal.NotStarted);
        voucher.RefusalFor(200_000, default, Now.AddHours(1)).ShouldBeNull();
        voucher.RefusalFor(200_000, default, Now.AddHours(2)).ShouldBe(VoucherRefusal.Ended);
    }

    [Theory]
    [InlineData(199_999, 0, 0, VoucherRefusal.BelowMinimum)]
    [InlineData(200_000, 9, 0, null)]
    [InlineData(200_000, 10, 0, VoucherRefusal.UsedUp)]
    [InlineData(200_000, 5, 1, VoucherRefusal.AlreadyUsed)]
    [InlineData(200_000, 10, 1, VoucherRefusal.AlreadyUsed)]
    public void Is_refused_with_the_reason(long subtotal, int used, int byAccount, VoucherRefusal? expected) =>
        Create(Terms).RefusalFor(subtotal, new VoucherUses(used, byAccount), Now).ShouldBe(expected);

    [Fact]
    public void Without_a_minimum_it_still_needs_an_order_line()
    {
        var voucher = Create(Terms with { MinimumSpend = null });

        voucher.RefusalFor(1, default, Now).ShouldBeNull();
        voucher.RefusalFor(0, default, Now).ShouldBe(VoucherRefusal.BelowMinimum);
    }

    [Fact]
    public void Must_end_after_it_starts_in_the_future_and_have_uses()
    {
        Should.Throw<DomainRuleViolation>(() => Create(Terms with { EndsAt = Terms.StartsAt }));
        Should.Throw<DomainRuleViolation>(() => Create(Terms with { StartsAt = Now.AddHours(-2), EndsAt = Now.AddHours(-1) }));
        Should.Throw<DomainRuleViolation>(() => Create(Terms with { TotalUses = 0 }));
        Should.Throw<DomainRuleViolation>(() => Create(Terms with { UsesPerAccount = 0 }));
    }

    [Fact]
    public void Anything_can_change_while_nobody_uses_it()
    {
        var voucher = Create(Terms);

        voucher.Change(Terms with { Code = VoucherCode.From("OTHER"), Discount = VoucherDiscount.OfAmount(Money.From(1)), TotalUses = 5 }, used: 0, Now);

        (voucher.Code.Value, voucher.Discount.Of(100), voucher.TotalUses, voucher.Version).ShouldBe(("OTHER", 1, 5, 2));
    }

    [Fact]
    public void Once_used_it_can_only_end_earlier_or_get_more_uses()
    {
        var voucher = Create(Terms with { EndsAt = Terms.EndsAt.AddTicks(7) });

        voucher.Change(Terms with { EndsAt = Now.AddHours(3), TotalUses = 20 }, used: 1, Now);
        (voucher.EndsAt, voucher.TotalUses).ShouldBe((Now.AddHours(3), 20));

        var current = Terms with { EndsAt = Now.AddHours(3), TotalUses = 20 };
        VoucherTerms[] refused =
        [
            current with { Code = VoucherCode.From("OTHER") },
            current with { Discount = VoucherDiscount.OfPercent(11, Money.From(50_000)) },
            current with { MinimumSpend = null },
            current with { StartsAt = Now.AddHours(1) },
            current with { EndsAt = Now.AddHours(4) },
            current with { TotalUses = 19 },
            current with { UsesPerAccount = 2 },
        ];
        foreach (var terms in refused) Should.Throw<DomainRuleViolation>(() => voucher.Change(terms, used: 1, Now));
    }

    [Fact]
    public void Ending_it_twice_is_the_same_as_once_even_before_it_starts()
    {
        var voucher = Create(Terms with { StartsAt = Now.AddHours(1) });

        voucher.End(Now);
        voucher.End(Now.AddMinutes(1));

        voucher.StatusAt(Now).ShouldBe(VoucherStatus.Ended);
        (voucher.EndsAt, voucher.Version).ShouldBe((Now, 2));
    }

    private static Voucher Create(VoucherTerms terms) => Voucher.Create(VoucherId.New(), MerchantId.New(), terms, Now);
}
