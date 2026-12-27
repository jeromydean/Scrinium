namespace Scrinium.Core.Health;

/// <summary>Decides whether a process is live, silent or stopped from its heartbeat (ADMIN-1).</summary>
public static class HeartbeatStates
{
  /// <summary>Missed heartbeats after which a process that didn't say it stopped counts as silent.</summary>
  public const int SilentAfterIntervals = 3;

  /// <summary>How long after its last heartbeat a process that didn't say it stopped counts as silent.</summary>
  /// <param name="interval">How often processes write heartbeats.</param>
  public static TimeSpan SilentAfter(TimeSpan interval) => interval * SilentAfterIntervals;

  /// <summary>The state of <paramref name="heartbeat"/> at the database time <paramref name="now"/>.</summary>
  /// <param name="heartbeat">The process's last heartbeat.</param>
  /// <param name="now">The database's current time (UTC), the clock <see cref="ServiceHeartbeat.LastSeenAt"/> uses.</param>
  /// <param name="interval">How often processes write heartbeats.</param>
  /// <exception cref="ArgumentNullException"><paramref name="heartbeat"/> is null.</exception>
  public static InstanceState Of(ServiceHeartbeat heartbeat, DateTime now, TimeSpan interval)
  {
    ArgumentNullException.ThrowIfNull(heartbeat);
    if (heartbeat.StoppedAt is not null)
    {
      return InstanceState.Stopped;
    }

    return now - heartbeat.LastSeenAt > SilentAfter(interval) ? InstanceState.Silent : InstanceState.Live;
  }
}