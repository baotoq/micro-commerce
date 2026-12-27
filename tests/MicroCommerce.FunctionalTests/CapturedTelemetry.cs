using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace MicroCommerce.FunctionalTests;

/// <summary>The spans the app recorded. It sees only the sources the app registered, as an exporter would.</summary>
public sealed class CapturedSpans : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _spans = new();

    public override void OnEnd(Activity data) => _spans.Enqueue(data);

    public IReadOnlyList<Activity> InTrace(ActivityTraceId id) => _spans.Where(s => s.TraceId == id).ToList();
}

/// <summary>The totals of the app's counters at the last flush, by instrument and tags: <c>name{key=value}</c>.</summary>
public sealed class CapturedCounters : BaseExporter<Metric>
{
    private readonly ConcurrentDictionary<string, long> _totals = new();

    public long this[string counter] => _totals.GetValueOrDefault(counter);

    public override ExportResult Export(in Batch<Metric> batch)
    {
        foreach (var metric in batch)
        {
            if (metric.MetricType != MetricType.LongSum) continue;
            foreach (ref readonly var point in metric.GetMetricPoints())
            {
                var tags = new List<string>();
                foreach (var tag in point.Tags) tags.Add($"{tag.Key}={tag.Value}");
                _totals[$"{metric.Name}{{{string.Join(',', tags.Order())}}}"] = point.GetSumLong();
            }
        }

        return ExportResult.Success;
    }
}
