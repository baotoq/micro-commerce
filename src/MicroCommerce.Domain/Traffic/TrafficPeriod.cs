namespace MicroCommerce.Domain.Traffic;

/// <summary>
/// A run of whole days ending today, and the run of equal length before it. A day is a calendar day in
/// Vietnam time (FR-010), which has no daylight saving time.
/// </summary>
public sealed record TrafficPeriod(DateOnly From, DateOnly To)
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static readonly IReadOnlyList<int> AllowedDays = [7, 30, 90];

    public static TrafficPeriod LastDays(int days, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);
        return new TrafficPeriod(today.AddDays(1 - days), today);
    }

    public int Days => To.DayNumber - From.DayNumber + 1;

    public TrafficPeriod Previous => new(From.AddDays(-Days), From.AddDays(-1));

    public DateTimeOffset Start => StartOf(From);

    /// <summary>The first instant after the period.</summary>
    public DateTimeOffset End => StartOf(To.AddDays(1));

    public IEnumerable<DateOnly> EachDay() => Enumerable.Range(0, Days).Select(From.AddDays);

    private static DateTimeOffset StartOf(DateOnly day) => new(day, TimeOnly.MinValue, VietnamOffset);
}
