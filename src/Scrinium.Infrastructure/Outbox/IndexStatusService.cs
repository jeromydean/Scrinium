using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Uploads;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Reads the search indexer's outbox backlog (UI-29, API-2): pending deliveries (still tried), dead ones
/// (<see cref="OutboxDispatcher.MaxAttempts"/> reached) and the oldest pending one's time. The queries use
/// the partial index on pending deliveries; answers come from <see cref="IndexStatusCache"/> while fresh.
/// <see cref="IndexStatus.NeedsRebuild"/> comes from the running Workers' heartbeats (ADMIN-1).
/// </summary>
public sealed class IndexStatusService : IIndexStatusService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IndexStatusCache _cache;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public IndexStatusService(ScriniumDbContext dbContext, IndexStatusCache cache)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(cache);
    _dbContext = dbContext;
    _cache = cache;
  }

  /// <inheritdoc />
  public Task<IndexStatus> GetAsync(CancellationToken ct = default) => _cache.GetAsync(ReadAsync, ct);

  private async Task<IndexStatus> ReadAsync(CancellationToken ct)
  {
    IQueryable<OutboxDelivery> pending = _dbContext.OutboxDeliveries.AsNoTracking()
      .Where(d => d.Consumer == OutboxSubscriptions.SearchIndexer && d.ProcessedAt == null);
    IQueryable<OutboxDelivery> live = pending.Where(d => d.Attempts < OutboxDispatcher.MaxAttempts);
    int liveCount = await live.CountAsync(ct);
    int deadCount = await pending.CountAsync(d => d.Attempts >= OutboxDispatcher.MaxAttempts, ct);
    DateTime? oldest = liveCount == 0 ? null : await live.MinAsync(d => (DateTime?)d.CreatedAt, ct);
    List<ServiceHeartbeat> workers = await _dbContext.ServiceHeartbeats.AsNoTracking()
      .Where(h => h.Service == ServiceKind.Worker && h.StoppedAt == null)
      .ToListAsync(ct);
    return new IndexStatus(liveCount, deadCount, oldest is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null)
    {
      NeedsRebuild = IndexMappingReport.NeedsRebuild(workers),
    };
  }
}