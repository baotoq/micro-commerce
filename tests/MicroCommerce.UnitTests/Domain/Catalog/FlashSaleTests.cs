using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Catalog;

public class FlashSaleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Starts_and_ends_by_the_clock_alone()
    {
        var sale = Schedule(Now.AddHours(1), Now.AddHours(2));

        sale.StatusAt(Now).ShouldBe(FlashSaleStatus.Scheduled);
        sale.StatusAt(Now.AddHours(1)).ShouldBe(FlashSaleStatus.Running);
        sale.StatusAt(Now.AddHours(2)).ShouldBe(FlashSaleStatus.Ended);
        var running = FlashSale.RunningAt(Now.AddHours(1)).Compile();
        running(sale).ShouldBeTrue();
        FlashSale.RunningAt(Now.AddHours(2)).Compile()(sale).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(2, 3, true)]
    [InlineData(3, 4, false)]
    [InlineData(-1, 1, false)]
    public void Overlaps_only_when_a_moment_is_shared(int startHour, int endHour, bool expected)
    {
        var (from, to) = expected && startHour == 0 ? (0.5, 1.5) : (startHour, (double)endHour);

        FlashSale.Overlapping(Now.AddHours(from), Now.AddHours(to)).Compile()(Schedule(Now.AddHours(1), Now.AddHours(3))).ShouldBe(expected);
    }

    [Fact]
    public void Must_end_after_it_starts_in_the_future_and_within_seven_days()
    {
        Should.Throw<DomainRuleViolation>(() => Schedule(Now.AddHours(2), Now.AddHours(1)));
        Should.Throw<DomainRuleViolation>(() => Schedule(Now.AddHours(-2), Now.AddHours(-1)));
        Should.Throw<DomainRuleViolation>(() => Schedule(Now, Now.AddDays(7).AddSeconds(1)));
        Should.NotThrow(() => Schedule(Now, Now.AddDays(7)));
    }

    [Theory]
    [InlineData(100_000, 5)]
    [InlineData(90_000, 0)]
    public void Needs_a_price_below_the_normal_one_and_some_units(long price, int units) =>
        Should.Throw<DomainRuleViolation>(() => Schedule(Now, Now.AddHours(1), price: price, units: units));

    [Fact]
    public void Lists_each_variant_once()
    {
        var offer = new FlashSaleOfferSpec(VariantId.New(), Money.From(2), Money.From(1), 1);

        Should.Throw<DomainRuleViolation>(() =>
            FlashSale.Schedule(FlashSaleId.New(), MerchantId.New(), Now, Now.AddHours(1), null, [offer, offer], Now));
    }

    [Fact]
    public void Its_price_applies_until_its_units_are_sold()
    {
        CurrentPrice.Of(Money.From(100), 50, Offer(sold: 9)).ShouldBe(
            new CurrentPrice(Money.From(60), 50, new FlashSaleTerms(Id, Money.From(100), 1, 1, Now)));
        CurrentPrice.Of(Money.From(100), 50, Offer(sold: 10)).ShouldBe(new CurrentPrice(Money.From(100), 50, null));
        CurrentPrice.Of(Money.From(100), 50, null).ShouldBe(new CurrentPrice(Money.From(100), 50, null));
    }

    [Fact]
    public void Its_price_never_applies_when_it_is_not_lower() =>
        CurrentPrice.Of(Money.From(60), 50, Offer(sold: 0)).ShouldBe(new CurrentPrice(Money.From(60), 50, null));

    [Theory]
    [InlineData(3, 10, null, 0, 3, 3)]
    [InlineData(50, 0, 2, 0, 0, 0)]
    [InlineData(50, 10, 2, 0, 10, 2)]
    [InlineData(50, 10, 2, 2, 10, 0)]
    public void What_can_be_bought_is_bounded_by_availability_units_and_the_limit(
        int availability, int left, int? limit, int soldToAccount, int remaining, int canBuy)
    {
        var terms = CurrentPrice.Of(Money.From(100), availability, Offer(sold: 10 - left, limit, soldToAccount)).FlashSale;

        (terms?.Remaining ?? 0, terms?.CanBuy ?? 0).ShouldBe((remaining, canBuy));
    }

    private static readonly FlashSaleId Id = FlashSaleId.New();

    private static RunningOffer Offer(int sold, int? limit = null, int soldToAccount = 0) => new(Id, Money.From(60), 10, sold, Now, limit, soldToAccount);

    private static FlashSale Schedule(DateTimeOffset startsAt, DateTimeOffset endsAt, long price = 90_000, int units = 5) =>
        FlashSale.Schedule(FlashSaleId.New(), MerchantId.New(), startsAt, endsAt, null,
            [new FlashSaleOfferSpec(VariantId.New(), Money.From(100_000), Money.From(price), units)], Now);
}
