using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores each process's last heartbeat (ADMIN-1).</summary>
public interface IHeartbeatRepository
{
  /// <summary>Writes the process's heartbeat, stamped with the database's clock; a stopped row runs again.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="report"/> is null.</exception>
  Task UpsertAsync(HeartbeatReport report, CancellationToken ct = default);

  /// <summary>Marks the process stopped, on a clean shutdown. Does nothing when it has no row.</summary>
  /// <exception cref="ArgumentException"><paramref name="instanceId"/> is blank.</exception>
  Task MarkStoppedAsync(string instanceId, CancellationToken ct = default);

  /// <summary>Every heartbeat, by service and host.</summary>
  Task<IReadOnlyList<ServiceHeartbeat>> ListAsync(CancellationToken ct = default);

  /// <summary>Deletes the heartbeats the database hasn't seen for <paramref name="olderThan"/>.</summary>
  /// <returns>The number of rows deleted.</returns>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="olderThan"/> isn't positive.</exception>
  Task<int> PruneAsync(TimeSpan olderThan, CancellationToken ct = default);

  /// <summary>
  /// Deletes those of <paramref name="instanceIds"/> that stopped, or that the database hasn't seen for longer than
  /// <paramref name="silentAfter"/> (ADMIN-7). Running and unknown instances are skipped; each delete checks this itself,
  /// so an instance that reports again in the meantime stays.
  /// </summary>
  /// <returns>The ids deleted.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="instanceIds"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="silentAfter"/> isn't positive.</exception>
  Task<IReadOnlyList<string>> RemoveNotRunningAsync(IReadOnlyCollection<string> instanceIds, TimeSpan silentAfter, CancellationToken ct = default);

  /// <summary>The database's current time (UTC), the clock <see cref="ServiceHeartbeat.LastSeenAt"/> uses.</summary>
  Task<DateTime> GetDatabaseNowAsync(CancellationToken ct = default);
}