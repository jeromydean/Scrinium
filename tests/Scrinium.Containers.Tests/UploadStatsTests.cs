using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// ADMIN-1 slice 4 on PostgreSQL: uploads per day with AT TIME ZONE and stage times with lag and percentile_cont.
// The class's tests share a database, so each uses its own days and leaves no job due.
public sealed class UploadStatsTests
{
  private const string Worker = "stats/0";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

  private readonly PostgresFixture _postgres;

  public UploadStatsTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [ContainerFact]
  public async Task GetUploadsPerDayAsync_Jobs_CountsEachDayInTheTimeZone()
  {
    // 23:00 on 31 May in New York, although 1 June in UTC.
    FakeTimeProvider time = new(new DateTimeOffset(2026, 6, 1, 3, 0, 0, TimeSpan.Zero));
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobRepository jobs = new(context, time);
      SourceFile file = await AddFileAsync(context);
      await RunAsync(jobs, file, time, fail: true);
      time.SetUtcNow(new DateTimeOffset(2026, 6, 1, 15, 0, 0, TimeSpan.Zero));
      await RunAsync(jobs, file, time, fail: false, IngestionStage.Split, IngestionStage.Extract, IngestionStage.Barcodes, IngestionStage.Ocr, IngestionStage.Attach);
      await RunAsync(jobs, file, time, fail: true);

      // Still running: deferred far ahead, so no later claim takes it.
      IngestionJob running = await AddJobAsync(jobs, file, time);
      Assert.Equal(running.Id, (await jobs.ClaimAsync(Worker, Lease, Ct))?.Id);
      Assert.True(await jobs.DeferAsync(running.Id, Worker, new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc), Ct));

      IReadOnlyList<UploadDay> days = await new UploadStatsRepository(context).GetUploadsPerDayAsync(new StatsPeriod(new DateOnly(2026, 5, 30), 3, NewYork), Ct);

      Assert.Equal(
        [
          new UploadDay(new DateOnly(2026, 5, 30), 0, 0, 0, 0),
          new UploadDay(new DateOnly(2026, 5, 31), 1, 0, 1, 0),
          new UploadDay(new DateOnly(2026, 6, 1), 3, 1, 1, 1),
        ],
        days);
    }
  }

  [ContainerFact]
  public async Task GetStageTimesAsync_FinishedStages_PercentilesFromThePreviousEvent()
  {
    FakeTimeProvider time = new(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IngestionJobRepository jobs = new(context, time);
      SourceFile file = await AddFileAsync(context);
      await RunAsync(jobs, file, time, TimeSpan.FromSeconds(10), fail: true, IngestionStage.Split, IngestionStage.Extract);
      await RunAsync(jobs, file, time, TimeSpan.FromSeconds(30), fail: true, IngestionStage.Split);

      // A retried split counts its last attempt only: 4 s.
      IngestionJob retried = await AddJobAsync(jobs, file, time);
      Assert.Equal(retried.Id, (await jobs.ClaimAsync(Worker, Lease, Ct))?.Id);
      time.Advance(TimeSpan.FromSeconds(50));
      Assert.True(await jobs.RetryLaterAsync(retried.Id, Worker, "Timeout", time.GetUtcNow().UtcDateTime, Ct));
      Assert.Equal(retried.Id, (await jobs.ClaimAsync(Worker, Lease, Ct))?.Id);
      time.Advance(TimeSpan.FromSeconds(4));
      Assert.True(await jobs.AdvanceAsync(retried.Id, Worker, IngestionStage.Split, null, Lease, Ct));
      Assert.True(await jobs.FailAsync(retried.Id, Worker, "stopped", null, Ct));

      IReadOnlyList<StageTime> times = await new UploadStatsRepository(context).GetStageTimesAsync(new StatsPeriod(new DateOnly(2026, 7, 1), 1, TimeZoneInfo.Utc), Ct);

      // Split took 4, 10 and 30 s: the median is 10 and the 95th percentile 10 + 0.9 × 20.
      Assert.Collection(
        times,
        split => Assert.Equal((IngestionStage.Split, 10, 28, 3), (split.Stage, split.MedianSeconds, Math.Round(split.P95Seconds, 6), split.Count)),
        extract => Assert.Equal(new StageTime(IngestionStage.Extract, 10, 10, 1), extract));
    }
  }

  private static async Task<SourceFile> AddFileAsync(ScriniumDbContext context)
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "a.pdf", ContentTypes.Pdf, 10, Convert.ToHexStringLower(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()));
    context.SourceFiles.Add(file);
    await context.SaveChangesAsync(Ct);
    return file;
  }

  private static async Task<IngestionJob> AddJobAsync(IngestionJobRepository jobs, SourceFile file, TimeProvider time)
  {
    IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, time.GetUtcNow(), TestPrincipals.Alice);
    await jobs.AddAsync(job, Ct);
    return job;
  }

  private static Task RunAsync(IngestionJobRepository jobs, SourceFile file, FakeTimeProvider time, bool fail, params IngestionStage[] stages) =>
    RunAsync(jobs, file, time, TimeSpan.Zero, fail, stages);

  // Claims a new job, finishes the stages, each taking the same time, and fails it when asked.
  private static async Task RunAsync(IngestionJobRepository jobs, SourceFile file, FakeTimeProvider time, TimeSpan each, bool fail, params IngestionStage[] stages)
  {
    IngestionJob job = await AddJobAsync(jobs, file, time);
    Assert.Equal(job.Id, (await jobs.ClaimAsync(Worker, Lease, Ct))?.Id);
    foreach (IngestionStage stage in stages)
    {
      time.Advance(each);
      Assert.True(await jobs.AdvanceAsync(job.Id, Worker, stage, null, Lease, Ct));
    }

    if (fail)
    {
      Assert.True(await jobs.FailAsync(job.Id, Worker, "IOException: broken", null, Ct));
    }
  }
}