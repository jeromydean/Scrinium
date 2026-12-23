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

  /// <summary>The database's current time (UTC), the clock <see cref="ServiceHeartbeat.LastSeenAt"/> uses.</summary>
  Task<DateTime> GetDatabaseNowAsync(CancellationToken ct = default);
}