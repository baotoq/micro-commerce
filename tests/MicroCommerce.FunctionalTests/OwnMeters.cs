using System.Diagnostics.Metrics;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// For a second copy of the app in the test process. OpenTelemetry listens to meters by name across the whole
/// process, so when a copy stops and disposes its meters, the shared app's own figures would no longer be exported.
/// These meters have names that nothing listens to.
/// </summary>
public sealed class OwnMeters : IMeterFactory
{
    private readonly List<Meter> _meters = [];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(new MeterOptions($"copy.{options.Name}") { Version = options.Version, Tags = options.Tags, Scope = this });
        lock (_meters) _meters.Add(meter);
        return meter;
    }

    public void Dispose()
    {
        lock (_meters) _meters.ForEach(m => m.Dispose());
    }
}
