using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class HeartbeatStatesTests
{
  private static readonly DateTime Seen = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
  private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

  [Theory]
  [InlineData(0, InstanceState.Live)]
  [InlineData(90, InstanceState.Live)]
  [InlineData(91, InstanceState.Silent)]
  public void Of_RunningInstance_IsSilentOnlyAfterThreeMissedIntervals(int secondsSinceSeen, InstanceState expected)
  {
    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(Report(), Seen);

    Assert.Equal(expected, HeartbeatStates.Of(heartbeat, Seen.AddSeconds(secondsSinceSeen), Interval));
  }

  [Fact]
  public void Of_StoppedInstance_IsStoppedEvenWhenLongSilent()
  {
    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(Report(), Seen);
    heartbeat.MarkStopped(Seen);

    Assert.Equal(InstanceState.Stopped, HeartbeatStates.Of(heartbeat, Seen.AddDays(1), Interval));
  }

  [Fact]
  public void Of_NullHeartbeat_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => HeartbeatStates.Of(null!, Seen, Interval));
  }

  internal static HeartbeatReport Report(string instanceId = "host-1", IReadOnlyList<CheckedDependency>? checks = null) =>
    new(instanceId, ServiceKind.Worker, "host", "1.0.0", Seen.AddMinutes(-5), Seen, "20261223000000_Test", checks ?? [], null);
}