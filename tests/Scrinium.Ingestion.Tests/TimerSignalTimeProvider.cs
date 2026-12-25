using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace Scrinium.Ingestion.Tests;

/// <summary>Fake time that tells the test when code under test has started a timer, so the test can advance past it without guessing.</summary>
/// <param name="start">The time it starts at.</param>
public sealed class TimerSignalTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
  private readonly Channel<TimeSpan> _timers = Channel.CreateUnbounded<TimeSpan>();

  /// <inheritdoc/>
  public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
  {
    ITimer timer = base.CreateTimer(callback, state, dueTime, period);
    _timers.Writer.TryWrite(dueTime);
    return timer;
  }

  /// <summary>Waits until one more timer was started and returns its due time.</summary>
  /// <exception cref="TimeoutException">None was started within 30 s.</exception>
  public Task<TimeSpan> WaitForTimerAsync(CancellationToken ct) =>
    _timers.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), ct);
}