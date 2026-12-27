using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Scrinium.Core.Constants;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Removes stopped and silent processes from System status for an admin (ADMIN-7): deletes their heartbeats and writes
/// <see cref="OutboxMessageTypes.ServiceInstancesRemoved"/> with the caller as its actor, in one transaction. A process
/// that still runs is never removed, and one that was only cut off comes back with its next heartbeat.
/// </summary>
public sealed class InstanceRemovalService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IHeartbeatRepository _heartbeats;
  private readonly IAdminEventWriter _events;
  private readonly HealthOptions _options;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public InstanceRemovalService(ScriniumDbContext dbContext, IHeartbeatRepository heartbeats, IAdminEventWriter events, IOptions<HealthOptions> options)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(heartbeats);
    ArgumentNullException.ThrowIfNull(events);
    ArgumentNullException.ThrowIfNull(options);
    _dbContext = dbContext;
    _heartbeats = heartbeats;
    _events = events;
    _options = options.Value;
  }

  /// <summary>Removes those of <paramref name="instanceIds"/> that aren't running. Writes no event when there are none.</summary>
  /// <returns>How many were removed.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="instanceIds"/> is null.</exception>
  public async Task<int> RemoveAsync(IReadOnlyCollection<string> instanceIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(instanceIds);
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      IReadOnlyList<string> removed = await _heartbeats.RemoveNotRunningAsync(instanceIds, HeartbeatStates.SilentAfter(_options.HeartbeatInterval), ct);
      if (removed.Count > 0)
      {
        await _events.WriteAsync(OutboxMessageTypes.ServiceInstancesRemoved, OutboxPayload.For(new ServiceInstancesRemoved(removed)), ct);
      }

      await transaction.CommitAsync(ct);
      return removed.Count;
    }
  }
}