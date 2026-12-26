using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.UnitTests.Domain.Traffic;

public class TrafficPeriodTests
{
    [Fact]
    public void Today_is_the_calendar_day_in_vietnam()
    {
        // 16:59 and 17:00 UTC are just before and at midnight in Vietnam.
        TrafficPeriod.LastDays(7, new(2026, 12, 26, 16, 59, 0, TimeSpan.Zero)).To.ShouldBe(new DateOnly(2026, 12, 26));
        TrafficPeriod.LastDays(7, new(2026, 12, 26, 17, 0, 0, TimeSpan.Zero)).To.ShouldBe(new DateOnly(2026, 12, 27));
    }

    [Fact]
    public void A_period_covers_whole_days_up_to_and_including_today()
    {
        var period = TrafficPeriod.LastDays(7, new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));

        (period.From, period.To, period.Days).ShouldBe((new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 26), 7));
        period.EachDay().Count().ShouldBe(7);
        period.Start.UtcDateTime.ShouldBe(new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc));
        period.End.UtcDateTime.ShouldBe(new DateTime(2026, 12, 26, 17, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void The_previous_period_has_equal_length_and_ends_where_this_one_starts()
    {
        var period = TrafficPeriod.LastDays(30, new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));

        period.Previous.Days.ShouldBe(30);
        period.Previous.End.ShouldBe(period.Start);
    }
}
