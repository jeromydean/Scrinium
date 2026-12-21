using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Stores ingestion jobs. Claiming copies the outbox's pattern (<see cref="OutboxRepository"/>): one
/// statement with <c>FOR UPDATE SKIP LOCKED</c> on PostgreSQL; every later change is an update
/// <c>WHERE "LockedBy" = @worker</c>, so a worker whose lease was taken over changes nothing.
/// </summary>
public sealed class IngestionJobRepository : IIngestionJobRepository
{
  // PostgreSQL only: SQLite has no FOR UPDATE SKIP LOCKED, so the tests take the plain path below.
  // Tested against PostgreSQL by IngestionJobClaimTests (tests/Scrinium.Containers.Tests). The stage
  // names are IngestionStage.Done and IngestionStage.Failed.
  private const string ClaimSql = """
    UPDATE "IngestionJobs"
    SET "LockedUntil" = @until, "LockedBy" = @worker, "UpdatedAt" = @now
    WHERE "Id" = (
      SELECT "Id"
      FROM "IngestionJobs"
      WHERE "Stage" NOT IN ('Done', 'Failed')
        AND "NotBefore" <= @now
        AND ("LockedUntil" IS NULL OR "LockedUntil" < @now)
      ORDER BY "NotBefore", "CreatedAt"
      LIMIT 1
      FOR UPDATE SKIP LOCKED)
    RETURNING "Id" AS "Value"
    """;

  private readonly ScriniumDbContext _dbContext;
  private readonly TimeProvider _timeProvider;

  public IngestionJobRepository(ScriniumDbContext dbContext, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _timeProvider = timeProvider;
  }

  public async Task AddAsync(IngestionJob job, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(job);
    await _dbContext.IngestionJobs.AddAsync(job, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  public async Task<IngestionJob?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    return await _dbContext.IngestionJobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct);
  }

  public async Task<IngestionJob?> ClaimAsync(string worker, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

    DateTime now = UtcNow();
    Identity? claimed = _dbContext.Database.IsNpgsql()
      ? await ClaimOnPostgresAsync(worker, now, now + lease, ct)
      : await ClaimWithoutRowLocksAsync(worker, now, now + lease, ct);

    return claimed is null ? null : await GetByIdAsync(claimed, ct);
  }

  public async Task<bool> AdvanceAsync(Identity jobId, string worker, IngestionStage nextStage, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);
    if (nextStage == IngestionStage.Failed)
    {
      throw new ArgumentException("Use FailAsync to fail a job.", nameof(nextStage));
    }

    DateTime now = UtcNow();
    bool finished = nextStage == IngestionStage.Done;
    DateTime? until = finished ? null : now + lease;
    string? lockedBy = finished ? null : worker;
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.Stage, nextStage)
        .SetProperty(j => j.Attempts, 0)
        .SetProperty(j => j.LockedUntil, until)
        .SetProperty(j => j.LockedBy, lockedBy)
        .SetProperty(j => j.UpdatedAt, now),
      ct);
    return updated == 1;
  }

  public async Task<bool> DeferAsync(Identity jobId, string worker, DateTime notBefore, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    DateTime now = UtcNow();
    DateTime due = DateTime.SpecifyKind(notBefore, DateTimeKind.Utc);
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.NotBefore, due)
        .SetProperty(j => j.LockedUntil, (DateTime?)null)
        .SetProperty(j => j.LockedBy, (string?)null)
        .SetProperty(j => j.UpdatedAt, now),
      ct);
    return updated == 1;
  }

  public async Task<bool> RetryLaterAsync(Identity jobId, string worker, string errorMessage, DateTime notBefore, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(errorMessage);

    DateTime now = UtcNow();
    DateTime due = DateTime.SpecifyKind(notBefore, DateTimeKind.Utc);
    string error = IngestionJob.TruncateError(errorMessage);
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.Attempts, j => j.Attempts + 1)
        .SetProperty(j => j.LastError, error)
        .SetProperty(j => j.NotBefore, due)
        .SetProperty(j => j.LockedUntil, (DateTime?)null)
        .SetProperty(j => j.LockedBy, (string?)null)
        .SetProperty(j => j.UpdatedAt, now),
      ct);
    return updated == 1;
  }

  public async Task<bool> FailAsync(Identity jobId, string worker, string errorMessage, string? rejectionReason, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(errorMessage);

    DateTime now = UtcNow();
    string error = IngestionJob.TruncateError(errorMessage);
    string? reason = rejectionReason is null ? null : IngestionJob.TruncateRejectionReason(rejectionReason);
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.Stage, IngestionStage.Failed)
        .SetProperty(j => j.Attempts, j => j.Attempts + 1)
        .SetProperty(j => j.LastError, error)
        .SetProperty(j => j.RejectionReason, reason)
        .SetProperty(j => j.LockedUntil, (DateTime?)null)
        .SetProperty(j => j.LockedBy, (string?)null)
        .SetProperty(j => j.UpdatedAt, now),
      ct);
    return updated == 1;
  }

  public async Task<bool> HasUnfinishedForBundleAsync(Identity bundleId, Identity? exceptJobId = null, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return await Unfinished()
      .Where(j => j.BundleId == bundleId && (exceptJobId == null || j.Id != exceptJobId))
      .AnyAsync(ct);
  }

  public async Task<bool> HasUnfinishedForSourceFileAsync(Identity sourceFileId, Identity? exceptJobId = null, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    return await Unfinished()
      .Where(j => j.SourceFileId == sourceFileId && (exceptJobId == null || j.Id != exceptJobId))
      .AnyAsync(ct);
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
    Identity? candidate = await Unfinished()
      .Where(j => j.NotBefore <= now && (j.LockedUntil == null || j.LockedUntil < now))
      .OrderBy(j => j.NotBefore)
      .ThenBy(j => j.CreatedAt)
      .Select(j => j.Id)
      .FirstOrDefaultAsync(ct);
    if (candidate is null)
    {
      return null;
    }

    DateTime? lockedUntil = until;
    int updated = await _dbContext.IngestionJobs
      .Where(j => j.Id == candidate && (j.LockedUntil == null || j.LockedUntil < now))
      .ExecuteUpdateAsync(
        s => s
          .SetProperty(j => j.LockedUntil, lockedUntil)
          .SetProperty(j => j.LockedBy, worker)
          .SetProperty(j => j.UpdatedAt, now),
        ct);
    return updated == 1 ? candidate : null;
  }

  private IQueryable<IngestionJob> Unfinished() =>
    _dbContext.IngestionJobs.AsNoTracking().Where(j => j.Stage != IngestionStage.Done && j.Stage != IngestionStage.Failed);

  private IQueryable<IngestionJob> Held(Identity jobId, string worker) =>
    _dbContext.IngestionJobs.Where(j => j.Id == jobId && j.LockedBy == worker);

  private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;
}