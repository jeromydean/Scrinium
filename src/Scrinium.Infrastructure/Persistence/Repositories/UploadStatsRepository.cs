using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IUploadStatsReader"/> (ADMIN-1). On PostgreSQL both charts are computed by
/// the database (days with <c>AT TIME ZONE</c>, stage times with <c>lag</c> and <c>percentile_cont</c>), so no rows
/// are read; on another database (the SQLite tests) the same numbers are computed in memory. Tested against
/// PostgreSQL by <c>UploadStatsTests</c> (tests/Scrinium.Containers.Tests).
/// </summary>
public sealed class UploadStatsRepository : IUploadStatsReader
{
  private const string UploadsPerDaySql = """
    SELECT (j."CreatedAt" AT TIME ZONE @zone)::date AS "Day",
      count(*)::int AS "Uploads",
      (count(*) FILTER (WHERE j."Stage" = 'Done'))::int AS "Done",
      (count(*) FILTER (WHERE j."Stage" = 'Failed'))::int AS "Failed"
    FROM "IngestionJobs" AS j
    WHERE j."CreatedAt" >= @start AND j."CreatedAt" < @end
    GROUP BY 1
    """;

  // A stage's time runs from the job's previous event (of any kind) to its StageFinished.
  private const string StageTimesSql = """
    WITH timed AS (
      SELECT e."Stage", e."Kind", e."At",
        extract(epoch FROM e."At" - lag(e."At") OVER (PARTITION BY e."JobId" ORDER BY e."Id")) AS "Took"
      FROM "IngestionJobEvents" AS e
      WHERE e."JobId" IN (
        SELECT f."JobId" FROM "IngestionJobEvents" AS f
        WHERE f."Kind" = 'StageFinished' AND f."At" >= @start AND f."At" < @end)
    )
    SELECT t."Stage" AS "Stage",
      (percentile_cont(0.5) WITHIN GROUP (ORDER BY t."Took"))::double precision AS "MedianSeconds",
      (percentile_cont(0.95) WITHIN GROUP (ORDER BY t."Took"))::double precision AS "P95Seconds",
      count(*)::int AS "Count"
    FROM timed AS t
    WHERE t."Kind" = 'StageFinished' AND t."At" >= @start AND t."At" < @end AND t."Took" IS NOT NULL AND t."Stage" IS NOT NULL
    GROUP BY t."Stage"
    """;

  private readonly ScriniumDbContext _dbContext;

  /// <summary>Creates the reader.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="dbContext"/> is null.</exception>
  public UploadStatsRepository(ScriniumDbContext dbContext)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    _dbContext = dbContext;
  }

  /// <summary>The name PostgreSQL knows <paramref name="zone"/> by: its IANA id.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="zone"/> has no IANA id.</exception>
  public static string IanaIdOf(TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    if (zone.HasIanaId)
    {
      return zone.Id;
    }

    return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out string? iana)
      ? iana
      : throw new ArgumentException("The time zone has no IANA id.", nameof(zone));
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<UploadDay>> GetUploadsPerDayAsync(StatsPeriod period, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(period);
    DateTime start = period.StartUtc;
    DateTime end = period.EndUtc;
    List<DayRow> rows;
    if (_dbContext.Database.IsNpgsql())
    {
      rows = await _dbContext.Database
        .SqlQueryRaw<DayRow>(
          UploadsPerDaySql,
          new NpgsqlParameter("zone", IanaIdOf(period.Zone)),
          new NpgsqlParameter("start", start),
          new NpgsqlParameter("end", end))
        .ToListAsync(ct);
    }
    else
    {
      List<JobRow> jobs = await _dbContext.IngestionJobs.AsNoTracking()
        .Where(j => j.CreatedAt >= start && j.CreatedAt < end)
        .Select(j => new JobRow(j.CreatedAt, j.Stage))
        .ToListAsync(ct);
      rows = jobs
        .GroupBy(j => period.DayOf(j.CreatedAt))
        .Select(g => new DayRow(g.Key, g.Count(), g.Count(j => j.Stage == IngestionStage.Done), g.Count(j => j.Stage == IngestionStage.Failed)))
        .ToList();
    }

    Dictionary<DateOnly, DayRow> byDay = rows.ToDictionary(r => r.Day);
    List<UploadDay> days = [];
    for (int i = 0; i < period.Days; i++)
    {
      DateOnly day = period.FirstDay.AddDays(i);
      DayRow row = byDay.GetValueOrDefault(day) ?? new DayRow(day, 0, 0, 0);
      days.Add(new UploadDay(day, row.Uploads, row.Done, row.Failed, row.Uploads - row.Done - row.Failed));
    }

    return days;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<StageTime>> GetStageTimesAsync(StatsPeriod period, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(period);
    DateTime start = period.StartUtc;
    DateTime end = period.EndUtc;
    List<StageTime> times;
    if (_dbContext.Database.IsNpgsql())
    {
      List<StageRow> rows = await _dbContext.Database
        .SqlQueryRaw<StageRow>(StageTimesSql, new NpgsqlParameter("start", start), new NpgsqlParameter("end", end))
        .ToListAsync(ct);
      times = rows
        .Select(r => new StageTime(Enum.Parse<IngestionStage>(r.Stage), r.MedianSeconds, r.P95Seconds, r.Count))
        .ToList();
    }
    else
    {
      times = await StageTimesInMemoryAsync(start, end, ct);
    }

    return times.OrderBy(t => t.Stage).ToList();
  }

  private async Task<List<StageTime>> StageTimesInMemoryAsync(DateTime start, DateTime end, CancellationToken ct)
  {
    IQueryable<IngestionJobEvent> finished = _dbContext.IngestionJobEvents
      .Where(e => e.Kind == IngestionJobEventKind.StageFinished && e.At >= start && e.At < end);
    List<IngestionJobEvent> events = await _dbContext.IngestionJobEvents.AsNoTracking()
      .Where(e => finished.Any(f => f.JobId == e.JobId))
      .ToListAsync(ct);
    List<(IngestionStage Stage, double Seconds)> took = [];
    foreach (IGrouping<Core.ValueObjects.Identity, IngestionJobEvent> job in events.GroupBy(e => e.JobId))
    {
      IngestionJobEvent? previous = null;
      foreach (IngestionJobEvent e in job.OrderBy(e => e.Id))
      {
        if (previous is not null
          && e.Kind == IngestionJobEventKind.StageFinished
          && e.Stage is { } stage
          && e.At >= start
          && e.At < end)
        {
          took.Add((stage, (e.At - previous.At).TotalSeconds));
        }

        previous = e;
      }
    }

    return took
      .GroupBy(t => t.Stage)
      .Select(g =>
      {
        List<double> sorted = g.Select(t => t.Seconds).Order().ToList();
        return new StageTime(g.Key, Percentiles.Continuous(sorted, 0.5), Percentiles.Continuous(sorted, 0.95), sorted.Count);
      })
      .ToList();
  }

  private sealed record DayRow(DateOnly Day, int Uploads, int Done, int Failed);

  private sealed record JobRow(DateTime CreatedAt, IngestionStage Stage);

  private sealed record StageRow(string Stage, double MedianSeconds, double P95Seconds, int Count);
}