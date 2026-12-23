using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IProcessingQueueReader"/> (ADMIN-1). Reads the unfinished jobs, the failed
/// ones of the last week and the last hour's uploads, and sorts them in memory; never reads a file name. A job is
/// running while its lease is live, backing off while it isn't due yet, and waiting otherwise. Lease losses are the
/// job's <see cref="IngestionJobEventKind.LeaseLost"/> events since it last restarted.
/// </summary>
public sealed class ProcessingQueueRepository : IProcessingQueueReader
{
  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the reader.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public ProcessingQueueRepository(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <summary>The processing worker instance of a lease holder <c>&lt;instance&gt;/&lt;slot&gt;</c>.</summary>
  public static string InstanceOf(string lockedBy)
  {
    ArgumentNullException.ThrowIfNull(lockedBy);
    int slash = lockedBy.LastIndexOf('/');
    return slash > 0 ? lockedBy[..slash] : lockedBy;
  }

  /// <inheritdoc />
  public async Task<ProcessingBacklog> GetAsync(DateTime now, HealthThresholds thresholds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(thresholds);
    now = DateTime.SpecifyKind(now, DateTimeKind.Utc);
    IQueryable<IngestionJob> unfinished = _dbContext.IngestionJobs.AsNoTracking()
      .Where(j => j.Stage != IngestionStage.Done && j.Stage != IngestionStage.Failed);
    List<JobRow> jobs = await unfinished
      .Select(j => new JobRow(j.Id, j.Stage, j.NotBefore, j.LockedUntil, j.LockedBy, j.Attempts))
      .ToListAsync(ct);
    var events = await (
      from e in _dbContext.IngestionJobEvents.AsNoTracking()
      join j in unfinished on e.JobId equals j.Id
      where e.Kind == IngestionJobEventKind.LeaseLost || e.Kind == IngestionJobEventKind.Restarted
      select new { e.JobId, e.Kind, e.At, e.Id })
      .ToListAsync(ct);
    Dictionary<Identity, List<DateTime>> leaseLosses = events
      .GroupBy(e => e.JobId)
      .ToDictionary(
        g => g.Key,
        g =>
        {
          long restartedAfter = g.Where(e => e.Kind == IngestionJobEventKind.Restarted).Select(e => e.Id).DefaultIfEmpty(0).Max();
          return g.Where(e => e.Kind == IngestionJobEventKind.LeaseLost && e.Id > restartedAfter).Select(e => Utc(e.At)).Order().ToList();
        });

    List<StageBacklog> stages = [];
    foreach (IngestionStage stage in Enum.GetValues<IngestionStage>().Where(s => !IngestionStages.IsFinished(s)))
    {
      List<JobRow> atStage = jobs.Where(j => j.Stage == stage).ToList();
      stages.Add(new StageBacklog(
        stage,
        atStage.Count(j => !IsRunning(j, now) && Utc(j.NotBefore) <= now),
        atStage.Count(j => IsRunning(j, now)),
        atStage.Count(j => !IsRunning(j, now) && Utc(j.NotBefore) > now)));
    }

    List<StuckJob> stuck = [];
    DateTime? oldestWaiting = null;
    foreach (JobRow job in jobs)
    {
      DateTime? waitingSince = WaitingSince(job, now);
      if (waitingSince is { } since && (oldestWaiting is null || since < oldestWaiting))
      {
        oldestWaiting = since;
      }

      List<DateTime> losses = leaseLosses.GetValueOrDefault(job.Id) ?? [];
      if (StuckJobs.IsStuck(losses.Count, waitingSince, thresholds, now))
      {
        DateTime stuckSince = new[] { waitingSince, losses.Count == 0 ? null : losses[0] }.OfType<DateTime>().Min();
        stuck.Add(new StuckJob(job.Id, job.Stage, losses.Count, waitingSince, job.Attempts, stuckSince));
      }
    }

    List<InstanceJobs> byInstance = jobs
      .Where(j => IsRunning(j, now))
      .Select(j => j.LockedBy)
      .OfType<string>()
      .GroupBy(InstanceOf, StringComparer.Ordinal)
      .Select(g => new InstanceJobs(g.Key, g.Count()))
      .OrderBy(i => i.InstanceId, StringComparer.Ordinal)
      .ToList();

    DateTime? failedSince = now - ProcessingBacklog.FailureWindow;
    List<FailedJob> failed = (await _dbContext.IngestionJobs.AsNoTracking()
      .Where(j => j.Stage == IngestionStage.Failed && j.UpdatedAt >= failedSince)
      .Select(j => new { j.FailedStage, j.LastError, j.UpdatedAt })
      .ToListAsync(ct))
      .Select(j => new FailedJob(j.FailedStage ?? IngestionStage.Failed, j.LastError, Utc(j.UpdatedAt)))
      .ToList();

    DateTime hourAgo = now.AddHours(-1);
    var lastHour = await _dbContext.IngestionJobs.AsNoTracking()
      .Where(j => j.CreatedAt >= hourAgo)
      .Select(j => new { j.Stage, j.UpdatedAt })
      .ToListAsync(ct);
    List<DateTime> lastHourFailures = lastHour.Where(j => j.Stage == IngestionStage.Failed).Select(j => Utc(j.UpdatedAt)).ToList();

    return new ProcessingBacklog(
      stages,
      oldestWaiting,
      byInstance,
      stuck.OrderBy(s => s.StuckSince).ToList(),
      ErrorGroups.GroupFailures(failed),
      lastHour.Count,
      lastHourFailures.Count,
      lastHourFailures.Count == 0 ? null : lastHourFailures.Min());
  }

  private static bool IsRunning(JobRow job, DateTime now) => job.LockedUntil is { } until && Utc(until) >= now;

  // Due and not held: since it became due, or since the lease of the worker that held it ran out.
  private static DateTime? WaitingSince(JobRow job, DateTime now)
  {
    if (IsRunning(job, now) || Utc(job.NotBefore) > now)
    {
      return null;
    }

    DateTime due = Utc(job.NotBefore);
    return job.LockedUntil is { } until && Utc(until) > due ? Utc(until) : due;
  }

  private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

  private sealed record JobRow(Identity Id, IngestionStage Stage, DateTime NotBefore, DateTime? LockedUntil, string? LockedBy, int Attempts);
}