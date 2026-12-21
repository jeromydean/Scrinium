using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Stores rendition requests (RENDER-1). On PostgreSQL, adding is one <c>INSERT ... ON CONFLICT DO
/// NOTHING</c>, so the API's concurrent requests for one missing rendition add one row, and claiming
/// is one statement with <c>FOR UPDATE SKIP LOCKED</c> that leases every due request of one source
/// file, so a file is opened once for all its missing renditions. Every later change is guarded by
/// <c>"LeaseOwner" = @worker</c>, like <see cref="IngestionJobRepository"/>.
/// </summary>
public sealed class RenditionRequestRepository : IRenditionRequestRepository
{
  // PostgreSQL only; SQLite takes the plain path below. Tested against PostgreSQL by
  // RenditionRequestTests (tests/Scrinium.Containers.Tests).
  private const string InsertSql = """
    INSERT INTO "RenditionRequests" ("SourceFileId", "SourceIndex", "Kind", "RequestedAt", "Attempts", "NotBefore")
    VALUES (@sourceFileId, @sourceIndex, @kind, @now, 0, @now)
    ON CONFLICT DO NOTHING
    """;

  // The file of the request due first, then every due, unleased request of that file that no other claim has locked.
  // Every row lock is taken with SKIP LOCKED and never waited for: a file has several rows, and two workers can pick
  // different rows of the same file in "first"; when the update then waited for the file's other rows, each waited
  // for the other (40P01 deadlock, ISSUE-14). Now each takes the rows it could lock, so a file's requests may be split
  // between workers at that moment, but no request is held twice and nobody waits.
  private const string ClaimSql = """
    WITH first AS (
      SELECT "SourceFileId"
      FROM "RenditionRequests"
      WHERE "FailedAt" IS NULL
        AND "NotBefore" <= @now
        AND ("LeaseUntil" IS NULL OR "LeaseUntil" < @now)
      ORDER BY "NotBefore", "RequestedAt"
      LIMIT 1
      FOR UPDATE SKIP LOCKED),
    file_rows AS (
      SELECT q."SourceFileId", q."SourceIndex", q."Kind"
      FROM "RenditionRequests" AS q
      JOIN first ON q."SourceFileId" = first."SourceFileId"
      WHERE q."FailedAt" IS NULL
        AND q."NotBefore" <= @now
        AND (q."LeaseUntil" IS NULL OR q."LeaseUntil" < @now)
      FOR UPDATE OF q SKIP LOCKED)
    UPDATE "RenditionRequests" AS r
    SET "LeaseOwner" = @worker, "LeaseUntil" = @until
    FROM file_rows
    WHERE r."SourceFileId" = file_rows."SourceFileId"
      AND r."SourceIndex" = file_rows."SourceIndex"
      AND r."Kind" = file_rows."Kind"
    RETURNING r."SourceFileId" AS "Value"
    """;

  private readonly ScriniumDbContext _dbContext;
  private readonly TimeProvider _timeProvider;

  public RenditionRequestRepository(ScriniumDbContext dbContext, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _timeProvider = timeProvider;
  }

  public async Task AddIfMissingAsync(Identity sourceFileId, int sourceIndex, RenditionKind kind, CancellationToken ct = default)
  {
    RenditionRequest request = RenditionRequest.Create(sourceFileId, sourceIndex, kind, _timeProvider.GetUtcNow());
    if (_dbContext.Database.IsNpgsql())
    {
      await _dbContext.Database.ExecuteSqlRawAsync(
        InsertSql,
        [
          new NpgsqlParameter("sourceFileId", sourceFileId.Value),
          new NpgsqlParameter("sourceIndex", sourceIndex),
          new NpgsqlParameter("kind", kind.ToString()),
          new NpgsqlParameter("now", request.RequestedAt),
        ],
        ct);
      return;
    }

    // SQLite serializes writers; the tests never race here.
    if (!await For(sourceFileId, sourceIndex, kind).AnyAsync(ct))
    {
      _dbContext.RenditionRequests.Add(request);
      await _dbContext.SaveChangesAsync(ct);
      _dbContext.Entry(request).State = EntityState.Detached;
    }
  }

  public async Task<bool> HasFailedAsync(Identity sourceFileId, int sourceIndex, RenditionKind kind, CancellationToken ct = default) =>
    await For(sourceFileId, sourceIndex, kind).AnyAsync(r => r.FailedAt != null, ct);

  public async Task<IReadOnlyList<RenditionRequest>> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

    DateTime now = UtcNow();
    DateTime until = now + lease;
    Identity? claimed = _dbContext.Database.IsNpgsql()
      ? await ClaimOnPostgresAsync(worker, now, until, ct)
      : await ClaimWithoutRowLocksAsync(worker, now, until, ct);
    if (claimed is null)
    {
      return [];
    }

    DateTime? leasedUntil = until;
    return await _dbContext.RenditionRequests.AsNoTracking()
      .Where(r => r.SourceFileId == claimed && r.LeaseOwner == worker && r.LeaseUntil == leasedUntil)
      .OrderBy(r => r.SourceIndex)
      .ThenBy(r => r.Kind)
      .ToListAsync(ct);
  }

  public async Task<int> CompleteAsync(Identity sourceFileId, string worker, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    return await Held(sourceFileId, worker).ExecuteDeleteAsync(ct);
  }

  public async Task<int> RetryLaterAsync(Identity sourceFileId, string worker, string errorMessage, DateTime notBefore, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(errorMessage);

    string error = RenditionRequest.TruncateError(errorMessage);
    DateTime due = DateTime.SpecifyKind(notBefore, DateTimeKind.Utc);
    return await Held(sourceFileId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(r => r.Attempts, r => r.Attempts + 1)
        .SetProperty(r => r.LastError, error)
        .SetProperty(r => r.NotBefore, due)
        .SetProperty(r => r.LeaseOwner, (string?)null)
        .SetProperty(r => r.LeaseUntil, (DateTime?)null),
      ct);
  }

  public async Task<int> FailAsync(Identity sourceFileId, string worker, string errorMessage, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(errorMessage);

    string error = RenditionRequest.TruncateError(errorMessage);
    DateTime? failedAt = UtcNow();
    return await Held(sourceFileId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(r => r.Attempts, r => r.Attempts + 1)
        .SetProperty(r => r.LastError, error)
        .SetProperty(r => r.FailedAt, failedAt)
        .SetProperty(r => r.LeaseOwner, (string?)null)
        .SetProperty(r => r.LeaseUntil, (DateTime?)null),
      ct);
  }

  private async Task<Identity?> ClaimOnPostgresAsync(string worker, DateTime now, DateTime until, CancellationToken ct)
  {
    List<Guid> claimed = await _dbContext.Database
      .SqlQueryRaw<Guid>(
        ClaimSql,
        new NpgsqlParameter("until", until),
        new NpgsqlParameter("worker", worker),
        new NpgsqlParameter("now", now))
      .ToListAsync(ct);
    return claimed.Count == 0 ? null : Identity.FromGuid(claimed[0]);
  }

  // SQLite serializes writers, so a read followed by a guarded update is enough there.
  private async Task<Identity?> ClaimWithoutRowLocksAsync(string worker, DateTime now, DateTime until, CancellationToken ct)
  {
    Identity? candidate = await Due(now)
      .OrderBy(r => r.NotBefore)
      .ThenBy(r => r.RequestedAt)
      .Select(r => r.SourceFileId)
      .FirstOrDefaultAsync(ct);
    if (candidate is null)
    {
      return null;
    }

    DateTime? leaseUntil = until;
    int updated = await Due(now)
      .Where(r => r.SourceFileId == candidate)
      .ExecuteUpdateAsync(
        s => s
          .SetProperty(r => r.LeaseOwner, worker)
          .SetProperty(r => r.LeaseUntil, leaseUntil),
        ct);
    return updated > 0 ? candidate : null;
  }

  private IQueryable<RenditionRequest> Due(DateTime now) =>
    _dbContext.RenditionRequests.Where(r => r.FailedAt == null && r.NotBefore <= now && (r.LeaseUntil == null || r.LeaseUntil < now));

  private IQueryable<RenditionRequest> For(Identity sourceFileId, int sourceIndex, RenditionKind kind)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    return _dbContext.RenditionRequests.AsNoTracking().Where(r => r.SourceFileId == sourceFileId && r.SourceIndex == sourceIndex && r.Kind == kind);
  }

  private IQueryable<RenditionRequest> Held(Identity sourceFileId, string worker) =>
    _dbContext.RenditionRequests.Where(r => r.SourceFileId == sourceFileId && r.LeaseOwner == worker);

  private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;
}