using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class OutboxRepository : IOutboxRepository
{
  // PostgreSQL only: SQLite has no FOR UPDATE SKIP LOCKED. Locking the inner rows and skipping the
  // ones another Worker is claiming lets several Workers claim at once without handing out a delivery
  // twice. Tested against PostgreSQL by OutboxClaimTests (tests/Scrinium.Containers.Tests).
  private const string ClaimSql = """
    UPDATE "OutboxDeliveries"
    SET "LockedUntil" = @until, "LockedBy" = @worker
    WHERE ("MessageId", "Consumer") IN (
      SELECT "MessageId", "Consumer"
      FROM "OutboxDeliveries"
      WHERE "Consumer" = @consumer
        AND "ProcessedAt" IS NULL
        AND "Attempts" < @maxAttempts
        AND ("LockedUntil" IS NULL OR "LockedUntil" < @now)
      ORDER BY "CreatedAt"
      LIMIT @batchSize
      FOR UPDATE SKIP LOCKED)
    RETURNING "MessageId" AS "Value"
    """;

  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;

  public OutboxRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
  }

  public async Task AddAsync(OutboxMessage message, CancellationToken ct = default)
  {
    await _dbContext.OutboxMessages.AddAsync(message, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  public async Task AddRangeAsync(IReadOnlyCollection<OutboxMessage> messages, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(messages);
    await _dbContext.OutboxMessages.AddRangeAsync(messages, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  public async Task<int> AddIndexMessagesForAllAsync(int batchSize, Actor actor, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
    ArgumentNullException.ThrowIfNull(actor);

    // Ids only: a million sheets is a few dozen MB, far less than loading the sheets.
    List<Identity> bundleIds = await _dbContext.Bundles.AsNoTracking().Select(b => b.Id).ToListAsync(ct);
    List<SheetInBundle> sheets = await _dbContext.Sheets.AsNoTracking().Select(s => new SheetInBundle(s.Id, s.BundleId)).ToListAsync(ct);

    // Bundles first, so a fresh index has the documents the sheets join to as early as possible.
    IEnumerable<(string Type, string Payload)> events = bundleIds
      .Select(id => (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(id)))
      .Concat(sheets.Select(s => (OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(s.SheetId, s.BundleId))));

    foreach ((string Type, string Payload)[] batch in events.Chunk(batchSize))
    {
      DateTimeOffset now = _timeProvider.GetUtcNow();
      List<OutboxMessage> messages = batch
        .Select(e => new OutboxMessage(_idGenerator.NewId(), e.Type, e.Payload, now.UtcDateTime, actor, now))
        .ToList();
      await _dbContext.OutboxMessages.AddRangeAsync(messages, ct);
      await _dbContext.SaveChangesAsync(ct);

      // Stop tracking the saved batch so memory stays flat across batches.
      foreach (OutboxMessage message in messages)
      {
        foreach (OutboxDelivery delivery in message.Deliveries)
        {
          _dbContext.Entry(delivery).State = EntityState.Detached;
        }

        _dbContext.Entry(message).State = EntityState.Detached;
      }
    }

    return bundleIds.Count + sheets.Count;
  }

  public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(string consumer, string worker, int batchSize, int maxAttempts, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

    DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
    List<Guid> claimed = await _dbContext.Database
      .SqlQueryRaw<Guid>(
        ClaimSql,
        new NpgsqlParameter("until", now + lease),
        new NpgsqlParameter("worker", worker),
        new NpgsqlParameter("consumer", consumer),
        new NpgsqlParameter("maxAttempts", maxAttempts),
        new NpgsqlParameter("now", now),
        new NpgsqlParameter("batchSize", batchSize))
      .ToListAsync(ct);

    if (claimed.Count == 0)
    {
      return [];
    }

    List<Identity> ids = claimed.Select(Identity.FromGuid).ToList();
    return await _dbContext.OutboxMessages
      .AsNoTracking()
      .Where(m => ids.Contains(m.Id))
      .OrderBy(m => m.CreatedAt)
      .ToListAsync(ct);
  }

  public async Task CompleteAsync(string consumer, string worker, IReadOnlyCollection<Identity> messageIds, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(messageIds);

    if (messageIds.Count == 0)
    {
      return;
    }

    DateTime? now = _timeProvider.GetUtcNow().UtcDateTime;
    List<Identity> ids = messageIds.ToList();
    await _dbContext.OutboxDeliveries
      .Where(d => d.Consumer == consumer && d.LockedBy == worker && ids.Contains(d.MessageId))
      .ExecuteUpdateAsync(
        s => s
          .SetProperty(d => d.ProcessedAt, now)
          .SetProperty(d => d.LockedBy, (string?)null)
          .SetProperty(d => d.LockedUntil, (DateTime?)null),
        ct);
  }

  public async Task<int?> FailAsync(string consumer, string worker, Identity messageId, string errorMessage, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(messageId);
    ArgumentNullException.ThrowIfNull(errorMessage);

    IQueryable<OutboxDelivery> held = _dbContext.OutboxDeliveries
      .Where(d => d.MessageId == messageId && d.Consumer == consumer && d.LockedBy == worker);

    // Read while the lease is still held, so no other Worker can change the count in between.
    int? attempts = await held.AsNoTracking().Select(d => (int?)d.Attempts).FirstOrDefaultAsync(ct);
    if (attempts is null)
    {
      return null;
    }

    string error = OutboxDelivery.TruncateError(errorMessage);
    int updated = await held.ExecuteUpdateAsync(
      s => s
        .SetProperty(d => d.Attempts, d => d.Attempts + 1)
        .SetProperty(d => d.LastError, error)
        .SetProperty(d => d.LockedBy, (string?)null)
        .SetProperty(d => d.LockedUntil, (DateTime?)null),
      ct);

    return updated == 0 ? null : attempts + 1;
  }

  private sealed record SheetInBundle(Identity SheetId, Identity BundleId);
}