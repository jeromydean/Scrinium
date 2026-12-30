using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IOutboxAdminRepository"/> (ADMIN-1). A dead delivery is one still unprocessed
/// after <see cref="OutboxDispatcher.MaxAttempts"/> attempts, as in the <c>outbox_dead_letters</c> view. Retrying
/// sets its attempts back to 0 so the next claim takes it, and on PostgreSQL notifies the Worker's channel (sent
/// at commit), since the insert trigger doesn't fire on an update. Tested against PostgreSQL by
/// <c>DeadLetterRetryTests</c> (tests/Scrinium.Containers.Tests).
/// </summary>
public sealed class OutboxAdminRepository : IOutboxAdminRepository
{
  // pg_notify, not NOTIFY: it can run as a plain query. The channel is NotifyChannel.Outbox's.
  private const string NotifySql = """
    SELECT pg_notify('scrinium_outbox', '')
    """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public OutboxAdminRepository(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<OutboxConsumerStatus>> GetConsumersAsync(IReadOnlyList<string> consumers, DateTime processedSince, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(consumers);
    DateTime? since = DateTime.SpecifyKind(processedSince, DateTimeKind.Utc);
    List<OutboxConsumerStatus> statuses = [];
    foreach (string consumer in consumers)
    {
      IQueryable<OutboxDelivery> pending = Deliveries().Where(d => d.Consumer == consumer && d.ProcessedAt == null);
      IQueryable<OutboxDelivery> live = pending.Where(d => d.Attempts < OutboxDispatcher.MaxAttempts);
      int liveCount = await live.CountAsync(ct);
      int deadCount = await pending.CountAsync(d => d.Attempts >= OutboxDispatcher.MaxAttempts, ct);
      DateTime? oldest = liveCount == 0 ? null : await live.MinAsync(d => (DateTime?)d.CreatedAt, ct);
      int processed = await Deliveries().CountAsync(d => d.Consumer == consumer && d.ProcessedAt != null && d.ProcessedAt >= since, ct);
      statuses.Add(new OutboxConsumerStatus(consumer, liveCount, deadCount, oldest is { } at ? Utc(at) : null, processed));
    }

    return statuses;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<DeadLetter>> ListDeadLettersAsync(CancellationToken ct = default)
  {
    var rows = await (
      from d in Deliveries()
      join m in _dbContext.OutboxMessages.AsNoTracking() on d.MessageId equals m.Id
      where d.ProcessedAt == null && d.Attempts >= OutboxDispatcher.MaxAttempts
      orderby d.CreatedAt, d.MessageId
      select new { d.MessageId, d.Consumer, m.Type, m.Payload, d.Attempts, d.LastError, d.CreatedAt })
      .ToListAsync(ct);
    return rows
      .Select(r =>
      {
        (Identity? entity, Identity? bundle) = Subject(r.Payload);
        return new DeadLetter(r.MessageId, r.Consumer, r.Type, entity, bundle, r.Attempts, r.LastError, Utc(r.CreatedAt));
      })
      .ToList();
  }

  /// <inheritdoc />
  public async Task<int> RetryDeadLettersAsync(IReadOnlyCollection<DeadLetterKey> deliveries, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(deliveries);
    int retried = 0;
    foreach (IGrouping<string, DeadLetterKey> byConsumer in deliveries.GroupBy(d => d.Consumer, StringComparer.Ordinal))
    {
      string consumer = byConsumer.Key;
      List<Identity> ids = byConsumer.Select(d => d.MessageId).Distinct().ToList();
      retried += await _dbContext.OutboxDeliveries
        .Where(d => d.Consumer == consumer && ids.Contains(d.MessageId) && d.ProcessedAt == null && d.Attempts >= OutboxDispatcher.MaxAttempts)
        .ExecuteUpdateAsync(
          s => s
            .SetProperty(d => d.Attempts, 0)
            .SetProperty(d => d.NotBefore, (DateTime?)null)
            .SetProperty(d => d.LockedBy, (string?)null)
            .SetProperty(d => d.LockedUntil, (DateTime?)null),
          ct);
    }

    if (retried > 0 && _dbContext.Database.IsNpgsql())
    {
      await _dbContext.Database.ExecuteSqlRawAsync(NotifySql, ct);
    }

    return retried;
  }

  private static (Identity? Entity, Identity? Bundle) Subject(string payload)
  {
    if (OutboxPayload.TryReadSheet(payload, out SheetDocumentKey? sheet) && sheet is not null)
    {
      return (sheet.SheetId, sheet.BundleId);
    }

    return OutboxPayload.TryReadEntityId(payload, out Identity? id) ? (id, null) : (null, null);
  }

  private IQueryable<OutboxDelivery> Deliveries() => _dbContext.OutboxDeliveries.AsNoTracking();

  private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}