using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IHeartbeatRepository"/> (ADMIN-1). On PostgreSQL the database's clock
/// (<c>now()</c>) stamps <see cref="ServiceHeartbeat.LastSeenAt"/>, so a process with a wrong clock can't look
/// alive; on SQLite (the tests) the <see cref="TimeProvider"/> stands in for it.
/// </summary>
public sealed class HeartbeatRepository : IHeartbeatRepository
{
  private const string DatabaseNowSql = """SELECT now() AS "Value" """;

  private readonly ScriniumDbContext _dbContext;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public HeartbeatRepository(ScriniumDbContext dbContext, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task UpsertAsync(HeartbeatReport report, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(report);
    DateTime seenAt = await GetDatabaseNowAsync(ct);
    ServiceHeartbeat? row = await _dbContext.ServiceHeartbeats.SingleOrDefaultAsync(h => h.InstanceId == report.InstanceId, ct);
    if (row is null)
    {
      await _dbContext.ServiceHeartbeats.AddAsync(ServiceHeartbeat.Create(report, seenAt), ct);
    }
    else
    {
      row.Report(report, seenAt);
    }

    await _dbContext.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task MarkStoppedAsync(string instanceId, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
    ServiceHeartbeat? row = await _dbContext.ServiceHeartbeats.SingleOrDefaultAsync(h => h.InstanceId == instanceId, ct);
    if (row is null)
    {
      return;
    }

    row.MarkStopped(await GetDatabaseNowAsync(ct));
    await _dbContext.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<ServiceHeartbeat>> ListAsync(CancellationToken ct = default)
  {
    List<ServiceHeartbeat> all = await _dbContext.ServiceHeartbeats.AsNoTracking().ToListAsync(ct);
    return all.OrderBy(h => h.Service).ThenBy(h => h.Host, StringComparer.Ordinal).ThenBy(h => h.InstanceId, StringComparer.Ordinal).ToList();
  }

  /// <inheritdoc />
  public async Task<int> PruneAsync(TimeSpan olderThan, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(olderThan, TimeSpan.Zero);
    DateTime cutoff = await GetDatabaseNowAsync(ct) - olderThan;
    return await _dbContext.ServiceHeartbeats.Where(h => h.LastSeenAt < cutoff).ExecuteDeleteAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<string>> RemoveNotRunningAsync(IReadOnlyCollection<string> instanceIds, TimeSpan silentAfter, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(instanceIds);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(silentAfter, TimeSpan.Zero);
    DateTime cutoff = await GetDatabaseNowAsync(ct) - silentAfter;
    List<string> removed = [];

    // One by one, to know which went; always in the same order, so two admins removing at once can't deadlock.
    foreach (string id in instanceIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
    {
      int deleted = await _dbContext.ServiceHeartbeats
        .Where(h => h.InstanceId == id && (h.StoppedAt != null || h.LastSeenAt < cutoff))
        .ExecuteDeleteAsync(ct);
      if (deleted > 0)
      {
        removed.Add(id);
      }
    }

    return removed;
  }

  /// <inheritdoc />
  public async Task<DateTime> GetDatabaseNowAsync(CancellationToken ct = default)
  {
    if (!_dbContext.Database.IsNpgsql())
    {
      return _timeProvider.GetUtcNow().UtcDateTime;
    }

    DateTime now = (await _dbContext.Database.SqlQueryRaw<DateTime>(DatabaseNowSql).ToListAsync(ct)).Single();
    return now.Kind == DateTimeKind.Utc ? now : DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc);
  }
}