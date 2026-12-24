using System.Diagnostics.Metrics;

namespace Scrinium.Infrastructure.Tests;

/// <summary>Makes real meters whose <see cref="Meter.Scope"/> is this factory, so a listener can tell them from other tests' meters.</summary>
public sealed class TestMeterFactory : IMeterFactory
{
  private readonly List<Meter> _meters = [];

  public Meter Create(MeterOptions options)
  {
    options.Scope = this;
    Meter meter = new(options);
    _meters.Add(meter);
    return meter;
  }

  public void Dispose()
  {
    foreach (Meter meter in _meters)
    {
      meter.Dispose();
    }
  }
}