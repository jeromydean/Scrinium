using Microsoft.Extensions.Time.Testing;

namespace Scrinium.Client.Tests;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that counts the timers created on it, so a test can wait until
/// the code under test has started its delay before advancing the clock.
/// </summary>
public sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
  private int _timersCreated;

  public int TimersCreated => Volatile.Read(ref _timersCreated);

  public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
  {
    ITimer timer = base.CreateTimer(callback, state, dueTime, period);
    Interlocked.Increment(ref _timersCreated);
    return timer;
  }
}