namespace Scrinium.Core.Health;

/// <summary>Whether a process is running, by its heartbeats (ADMIN-1).</summary>
public enum InstanceState
{
  /// <summary>Its last heartbeat is recent.</summary>
  Live = 0,

  /// <summary>It said nothing for <see cref="HeartbeatStates.SilentAfterIntervals"/> intervals and didn't say it stopped.</summary>
  Silent = 1,

  /// <summary>It stopped cleanly.</summary>
  Stopped = 2,
}