using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Stores ingestion jobs. Claiming copies the outbox's pattern (<see cref="OutboxRepository"/>): one
/// statement with <c>FOR UPDATE SKIP LOCKED</c> on PostgreSQL; every later change is an update
/// <c>WHERE "LockedBy" = @worker</c>, so a worker whose lease was taken over changes nothing. Each change
/// people should see in the upload's timeline also writes an <see cref="IngestionJobEvent"/>, in the
/// caller's transaction or, without one, in its own.
/// </summary>
public sealed class IngestionJobRepository : IIngestionJobRepository
{
  // PostgreSQL only: SQLite has no FOR UPDATE SKIP LOCKED, so the tests take the plain path below.
  // Tested against PostgreSQL by IngestionJobClaimTests (tests/Scrinium.Containers.Tests). The stage
  // names are IngestionStage.Done and IngestionStage.Failed. "PreviousLockedBy" is the holder whose lease ran out, or
  // null for a job nobody held: releasing a job clears it, so a holder left behind means the lease was lost (ADMIN-1).
  private const string ClaimSql = """
    WITH candidate AS (
      SELECT "Id", "LockedBy"
      FROM "IngestionJobs"
      WHERE "Stage" NOT IN ('Done', 'Failed')
        AND "NotBefore" <= @now
        AND ("LockedUntil" IS NULL OR "LockedUntil" < @now)
      ORDER BY "NotBefore", "CreatedAt"
      LIMIT 1
      FOR UPDATE SKIP LOCKED)
    UPDATE "IngestionJobs" AS j
    SET "LockedUntil" = @until, "LockedBy" = @worker, "UpdatedAt" = @now
    FROM candidate AS c
    WHERE j."Id" = c."Id"
    RETURNING j."Id" AS "Id", c."LockedBy" AS "PreviousLockedBy"
    """;


  /// <summary>The detail of a <see cref="IngestionJobEventKind.LeaseLost"/> event, shown in the upload's timeline.</summary>
  public const string LeaseLostDetail = "The processing worker stopped answering; picked up again";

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
    await _dbContext.IngestionJobEvents.AddAsync(IngestionJobEvent.Create(job.Id, job.CreatedAt, IngestionJobEventKind.Received, null, null), ct);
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
    using (IDbContextTransaction? own = await BeginUnlessInTransactionAsync(ct))
    {
      ClaimedRow? claimed = _dbContext.Database.IsNpgsql()
        ? await ClaimOnPostgresAsync(worker, now, now + lease, ct)
        : await ClaimWithoutRowLocksAsync(worker, now, now + lease, ct);
      if (claimed is null)
      {
        return null;
      }

      Identity jobId = Identity.FromGuid(claimed.Id);
      IngestionJob? job = await GetByIdAsync(jobId, ct);
      if (job is not null && claimed.PreviousLockedBy is not null)
      {
        await AddEventAsync(IngestionJobEvent.Create(jobId, now, IngestionJobEventKind.LeaseLost, job.Stage, LeaseLostDetail), ct);
      }

      await CommitOwnAsync(own, ct);
      return job;
    }
  }

  public async Task<bool> AdvanceAsync(Identity jobId, string worker, IngestionStage finishedStage, string? detail, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

    if (IngestionStages.IsFinished(finishedStage))
    {
      throw new ArgumentException("Only a stage that runs can finish; use FailAsync to fail a job.", nameof(finishedStage));
    }

    IngestionStage nextStage = IngestionStages.Next(finishedStage);
    DateTime now = UtcNow();
    bool finished = nextStage == IngestionStage.Done;
    DateTime? until = finished ? null : now + lease;
    string? lockedBy = finished ? null : worker;
    return await UpdateWithEventAsync(
      jobId,
      () => Held(jobId, worker).ExecuteUpdateAsync(
        s => s
          .SetProperty(j => j.Stage, nextStage)
          .SetProperty(j => j.Attempts, 0)
          .SetProperty(j => j.ProgressDone, (int?)null)
          .SetProperty(j => j.ProgressTotal, (int?)null)
          .SetProperty(j => j.LockedUntil, until)
          .SetProperty(j => j.LockedBy, lockedBy)
          .SetProperty(j => j.UpdatedAt, now),
        ct),
      IngestionJobEventKind.StageFinished,
      finishedStage,
      detail,
      now,
      ct);
  }

  public async Task<bool> RenewLeaseAsync(Identity jobId, string worker, TimeSpan lease, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

    DateTime now = UtcNow();
    DateTime? until = now + lease;
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.LockedUntil, until)
        .SetProperty(j => j.UpdatedAt, now),
      ct);
    return updated == 1;
  }

  public async Task<bool> ReportProgressAsync(Identity jobId, string worker, int done, int total, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentOutOfRangeException.ThrowIfNegative(done);
    ArgumentOutOfRangeException.ThrowIfLessThan(total, done);

    int? progressDone = done;
    int? progressTotal = total;
    int updated = await Held(jobId, worker).ExecuteUpdateAsync(
      s => s
        .SetProperty(j => j.ProgressDone, progressDone)
        .SetProperty(j => j.ProgressTotal, progressTotal)
        .SetProperty(j => j.UpdatedAt, UtcNow()),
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
    using (IDbContextTransaction? own = await BeginUnlessInTransactionAsync(ct))
    {
      HeldState? held = await FindHeldAsync(jobId, worker, ct);
      if (held is null)
      {
        return false;
      }

      int updated = await Held(jobId, worker).ExecuteUpdateAsync(
        s => s
          .SetProperty(j => j.Attempts, j => j.Attempts + 1)
          .SetProperty(j => j.LastError, error)
          .SetProperty(j => j.NotBefore, due)
          .SetProperty(j => j.LockedUntil, (DateTime?)null)
          .SetProperty(j => j.LockedBy, (string?)null)
          .SetProperty(j => j.UpdatedAt, now),
        ct);
      if (updated != 1)
      {
        return false;
      }

      string detail = string.Create(CultureInfo.InvariantCulture, $"Attempt {held.Attempts + 1} failed; trying again");
      await AddEventAsync(IngestionJobEvent.Create(jobId, now, IngestionJobEventKind.RetryScheduled, held.Stage, detail), ct);
      await CommitOwnAsync(own, ct);
      return true;
    }
  }

  public async Task<bool> FailAsync(Identity jobId, string worker, string errorMessage, string? rejectionReason, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);
    ArgumentNullException.ThrowIfNull(errorMessage);

    DateTime now = UtcNow();
    string error = IngestionJob.TruncateError(errorMessage);
    string? reason = rejectionReason is null ? null : IngestionJob.TruncateRejectionReason(rejectionReason);
    using (IDbContextTransaction? own = await BeginUnlessInTransactionAsync(ct))
    {
      HeldState? held = await FindHeldAsync(jobId, worker, ct);
      if (held is null)
      {
        return false;
      }

      IngestionStage? failedStage = held.Stage;
      int updated = await Held(jobId, worker).ExecuteUpdateAsync(
        s => s
          .SetProperty(j => j.Stage, IngestionStage.Failed)
          .SetProperty(j => j.FailedStage, failedStage)
          .SetProperty(j => j.Attempts, j => j.Attempts + 1)
          .SetProperty(j => j.LastError, error)
          .SetProperty(j => j.RejectionReason, reason)
          .SetProperty(j => j.ProgressDone, (int?)null)
          .SetProperty(j => j.ProgressTotal, (int?)null)
          .SetProperty(j => j.LockedUntil, (DateTime?)null)
          .SetProperty(j => j.LockedBy, (string?)null)
          .SetProperty(j => j.UpdatedAt, now),
        ct);
      if (updated != 1)
      {
        return false;
      }

      await AddEventAsync(IngestionJobEvent.Create(jobId, now, IngestionJobEventKind.Failed, held.Stage, reason ?? UploadStatus.GenericError), ct);
      await CommitOwnAsync(own, ct);
      return true;
    }
  }

  public async Task<bool> RestartAsync(Identity jobId, bool ownsSourceFile, IngestionStage stage, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    if (IngestionStages.IsFinished(stage))
    {
      throw new ArgumentException("A job restarts at a stage that runs.", nameof(stage));
    }

    DateTime now = UtcNow();
    return await UpdateWithEventAsync(
      jobId,
      () => _dbContext.IngestionJobs
        .Where(j => j.Id == jobId && j.Stage == IngestionStage.Failed)
        .ExecuteUpdateAsync(
          s => s
            .SetProperty(j => j.Stage, stage)
            .SetProperty(j => j.OwnsSourceFile, ownsSourceFile)
            .SetProperty(j => j.FailedStage, (IngestionStage?)null)
            .SetProperty(j => j.Attempts, 0)
            .SetProperty(j => j.LastError, (string?)null)
            .SetProperty(j => j.RejectionReason, (string?)null)
            .SetProperty(j => j.ProgressDone, (int?)null)
            .SetProperty(j => j.ProgressTotal, (int?)null)
            .SetProperty(j => j.NotBefore, now)
            .SetProperty(j => j.LockedUntil, (DateTime?)null)
            .SetProperty(j => j.LockedBy, (string?)null)
            .SetProperty(j => j.UpdatedAt, now),
          ct),
      IngestionJobEventKind.Restarted,
      null,
      null,
      now,
      ct);
  }

  public async Task<IReadOnlyList<IngestionJobEvent>> GetEventsAsync(Identity jobId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    return await _dbContext.IngestionJobEvents.AsNoTracking()
      .Where(e => e.JobId == jobId)
      .OrderBy(e => e.Id)
      .ToListAsync(ct);
  }

  public async Task<UploadListPage> ListAsync(UploadListQuery query, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentOutOfRangeException.ThrowIfLessThan(query.Limit, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(query.Limit, UploadListQuery.MaxLimit);

    IQueryable<IngestionJob> jobs = Filtered(Visible(query.Viewer), query.Filter, query.Viewer.PrincipalId);
    int skip = 0;
    if (query.After is { } after)
    {
      DateTime afterAt = after.CreatedAt;
      jobs = jobs.Where(j => j.CreatedAt <= afterAt);
      skip = after.Skip;
    }

    List<UploadListEntry> entries = await WithFacts(jobs, query.Viewer, newestFirst: true).Skip(skip).Take(query.Limit + 1).ToListAsync(ct);
    if (entries.Count <= query.Limit)
    {
      return new UploadListPage(entries, null);
    }

    entries.RemoveAt(entries.Count - 1);
    DateTime lastAt = entries[^1].Job.CreatedAt;
    int ties = entries.Count(e => e.Job.CreatedAt == lastAt);
    int previous = query.After is { } before && before.CreatedAt == lastAt ? before.Skip : 0;
    return new UploadListPage(entries, new UploadCursor(lastAt, previous + ties));
  }

  public async Task<UploadListEntry?> FindVisibleAsync(Identity jobId, UploadViewer viewer, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentNullException.ThrowIfNull(viewer);
    return await WithFacts(Visible(viewer).Where(j => j.Id == jobId), viewer, newestFirst: false).SingleOrDefaultAsync(ct);
  }

  public async Task<UploadCounts> CountAsync(UploadViewer viewer, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(viewer);
    IQueryable<IngestionJob> visible = Visible(viewer);
    int all = await visible.CountAsync(ct);
    int inProgress = await Filtered(visible, UploadListFilter.InProgress, viewer.PrincipalId).CountAsync(ct);
    int failed = await Filtered(visible, UploadListFilter.Failed, viewer.PrincipalId).CountAsync(ct);
    int mine = await Filtered(visible, UploadListFilter.Mine, viewer.PrincipalId).CountAsync(ct);
    return new UploadCounts(all, inProgress, failed, mine);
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

  private async Task<ClaimedRow?> ClaimOnPostgresAsync(string worker, DateTime now, DateTime until, CancellationToken ct)
  {
    List<ClaimedRow> claimed = await _dbContext.Database
      .SqlQueryRaw<ClaimedRow>(
        ClaimSql,
        new NpgsqlParameter("until", until),
        new NpgsqlParameter("worker", worker),
        new NpgsqlParameter("now", now))
      .ToListAsync(ct);
    return claimed.Count == 0 ? null : claimed[0];
  }

  // SQLite serializes writers, so a read followed by a guarded update is enough there.
  private async Task<ClaimedRow?> ClaimWithoutRowLocksAsync(string worker, DateTime now, DateTime until, CancellationToken ct)
  {
    var candidate = await Unfinished()
      .Where(j => j.NotBefore <= now && (j.LockedUntil == null || j.LockedUntil < now))
      .OrderBy(j => j.NotBefore)
      .ThenBy(j => j.CreatedAt)
      .Select(j => new { j.Id, j.LockedBy })
      .FirstOrDefaultAsync(ct);
    if (candidate is null)
    {
      return null;
    }

    Identity candidateId = candidate.Id;
    DateTime? lockedUntil = until;
    int updated = await _dbContext.IngestionJobs
      .Where(j => j.Id == candidateId && (j.LockedUntil == null || j.LockedUntil < now))
      .ExecuteUpdateAsync(
        s => s
          .SetProperty(j => j.LockedUntil, lockedUntil)
          .SetProperty(j => j.LockedBy, worker)
          .SetProperty(j => j.UpdatedAt, now),
        ct);
    return updated == 1 ? new ClaimedRow(candidateId.Value, candidate.LockedBy) : null;
  }

  // The rule of UploadStatus.From as a query: the caller uploaded it, or the bundle grants one of the
  // caller's tokens; with uploads.view-all, every upload.
  private IQueryable<IngestionJob> Visible(UploadViewer viewer)
  {
    IQueryable<IngestionJob> jobs = _dbContext.IngestionJobs.AsNoTracking();
    if (viewer.SeesAll)
    {
      return jobs;
    }

    Identity callerId = viewer.PrincipalId;
    List<string> tokens = viewer.Tokens.ToList();
    return jobs.Where(j =>
      j.UploadedBy == callerId
      || _dbContext.Acls.Any(a => a.ResourceId == j.BundleId && tokens.Contains(a.PrincipalToken)));
  }

  private static IQueryable<IngestionJob> Filtered(IQueryable<IngestionJob> jobs, UploadListFilter filter, Identity callerId) => filter switch
  {
    UploadListFilter.All => jobs,
    UploadListFilter.InProgress => jobs.Where(j => j.Stage != IngestionStage.Done && j.Stage != IngestionStage.Failed),
    UploadListFilter.Failed => jobs.Where(j => j.Stage == IngestionStage.Failed),
    UploadListFilter.Mine => jobs.Where(j => j.UploadedBy == callerId),
    _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unknown upload filter."),
  };

  // The file's facts (the page count of its conversion, if it has one), the bundle's number, and whether the
  // caller may read the bundle (else its file name is hidden); ordered before the projection, which the
  // database can't order by.
  private IQueryable<UploadListEntry> WithFacts(IQueryable<IngestionJob> jobs, UploadViewer viewer, bool newestFirst)
  {
    List<string> tokens = viewer.Tokens.ToList();
    var rows =
      from j in jobs
      join f in _dbContext.SourceFiles on j.SourceFileId equals f.Id
      from c in _dbContext.SourceFiles.Where(c => c.ConvertedFromId == f.Id).DefaultIfEmpty()
      from b in _dbContext.Bundles.Where(b => b.Id == j.BundleId).DefaultIfEmpty()
      select new
      {
        Job = j,
        File = f,
        ConversionPages = c != null ? c.PageCount : null,
        Number = b != null ? (long?)b.DocumentNumber : null,
        CanRead = _dbContext.Acls.Any(a => a.ResourceId == j.BundleId && tokens.Contains(a.PrincipalToken)),
      };
    if (newestFirst)
    {
      rows = rows.OrderByDescending(r => r.Job.CreatedAt).ThenByDescending(r => r.Job.Id);
    }

    return rows.Select(r => new UploadListEntry(r.Job, r.File.FileName, r.File.ContentType, r.File.SizeBytes, r.ConversionPages ?? r.File.PageCount, r.Number, r.CanRead));
  }

  private async Task<bool> UpdateWithEventAsync(Identity jobId, Func<Task<int>> update, IngestionJobEventKind kind, IngestionStage? stage, string? detail, DateTime now, CancellationToken ct)
  {
    using (IDbContextTransaction? own = await BeginUnlessInTransactionAsync(ct))
    {
      if (await update() != 1)
      {
        return false;
      }

      await AddEventAsync(IngestionJobEvent.Create(jobId, now, kind, stage, detail), ct);
      await CommitOwnAsync(own, ct);
      return true;
    }
  }

  private async Task AddEventAsync(IngestionJobEvent jobEvent, CancellationToken ct)
  {
    await _dbContext.IngestionJobEvents.AddAsync(jobEvent, ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  // A change and its event commit together: inside the caller's transaction, or in one of their own.
  private async Task<IDbContextTransaction?> BeginUnlessInTransactionAsync(CancellationToken ct) =>
    _dbContext.Database.CurrentTransaction is null ? await _dbContext.Database.BeginTransactionAsync(ct) : null;

  private static async Task CommitOwnAsync(IDbContextTransaction? own, CancellationToken ct)
  {
    if (own is not null)
    {
      await own.CommitAsync(ct);
    }
  }

  private async Task<HeldState?> FindHeldAsync(Identity jobId, string worker, CancellationToken ct) =>
    await Held(jobId, worker).AsNoTracking().Select(j => new HeldState(j.Stage, j.Attempts)).SingleOrDefaultAsync(ct);

  private sealed record HeldState(IngestionStage Stage, int Attempts);

  private sealed record ClaimedRow(Guid Id, string? PreviousLockedBy);

  private IQueryable<IngestionJob> Unfinished() =>
    _dbContext.IngestionJobs.AsNoTracking().Where(j => j.Stage != IngestionStage.Done && j.Stage != IngestionStage.Failed);

  private IQueryable<IngestionJob> Held(Identity jobId, string worker) =>
    _dbContext.IngestionJobs.Where(j => j.Id == jobId && j.LockedBy == worker);

  private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;
}