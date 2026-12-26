using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1 slice 4: uploads per day and time per stage, on SQLite (computed in memory there).
public sealed class UploadStatsRepositoryTests : IDisposable
{
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

  // 04:00 on 23 December in New York; the clock starts six hours earlier.
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Start.AddHours(-6));
  private readonly IngestionJobRepository _jobs;
  private readonly UploadStatsRepository _reader;
  private readonly SourceFile _file;

  public UploadStatsRepositoryTests()
  {
    _jobs = new IngestionJobRepository(_database.Context, _time);
    _reader = new UploadStatsRepository(_database.Context);
    _file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "file.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength));
    _database.Context.SourceFiles.Add(_file);
    _database.Context.SaveChanges();
  }

  public void Dispose() => _database.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task GetUploadsPerDayAsync_Jobs_CountsEachDayInTheTimeZone()
  {
    // 22:00 on 22 December in New York, although 23 December in UTC.
    await FailAsync();
    _time.Advance(TimeSpan.FromHours(6));
    await FinishAsync(IngestionStage.Split, IngestionStage.Extract, IngestionStage.Barcodes, IngestionStage.Ocr, IngestionStage.Attach);
    await FailAsync();
    await AddAsync();

    IReadOnlyList<UploadDay> days = await _reader.GetUploadsPerDayAsync(StatsPeriod.EndingToday(Start, 3, NewYork), Ct);

    Assert.Equal(
      [
        new UploadDay(new DateOnly(2026, 12, 21), 0, 0, 0, 0),
        new UploadDay(new DateOnly(2026, 12, 22), 1, 0, 1, 0),
        new UploadDay(new DateOnly(2026, 12, 23), 3, 1, 1, 1),
      ],
      days);
  }

  [Fact]
  public async Task GetUploadsPerDayAsync_OlderThanThePeriod_LeftOut()
  {
    await AddAsync();
    _time.Advance(TimeSpan.FromDays(2));

    IReadOnlyList<UploadDay> days = await _reader.GetUploadsPerDayAsync(StatsPeriod.EndingToday(_time.GetUtcNow(), 2, TimeZoneInfo.Utc), Ct);

    Assert.Equal(2, days.Count);
    Assert.All(days, d => Assert.Equal(0, d.Uploads));
  }

  [Fact]
  public async Task GetStageTimesAsync_FinishedStages_MedianAndPercentileFromThePreviousEvent()
  {
    await FinishAsync(TimeSpan.FromSeconds(10), IngestionStage.Split, IngestionStage.Extract);
    await FinishAsync(TimeSpan.FromSeconds(20), IngestionStage.Split);

    IReadOnlyList<StageTime> times = await _reader.GetStageTimesAsync(StatsPeriod.EndingToday(_time.GetUtcNow(), 7, TimeZoneInfo.Utc), Ct);

    Assert.Equal(
      [new StageTime(IngestionStage.Split, 15, 19.5, 2), new StageTime(IngestionStage.Extract, 10, 10, 1)],
      times);
  }

  [Fact]
  public async Task GetStageTimesAsync_RetriedStage_CountsTheLastAttempt()
  {
    IngestionJob job = await AddAsync();
    await ClaimAsync(job);
    _time.Advance(TimeSpan.FromSeconds(30));
    await _jobs.RetryLaterAsync(job.Id, "w/0", "Timeout", _time.GetUtcNow().UtcDateTime, Ct);
    await ClaimAsync(job);
    _time.Advance(TimeSpan.FromSeconds(4));
    await _jobs.AdvanceAsync(job.Id, "w/0", IngestionStage.Split, null, Lease, Ct);

    IReadOnlyList<StageTime> times = await _reader.GetStageTimesAsync(StatsPeriod.EndingToday(_time.GetUtcNow(), 7, TimeZoneInfo.Utc), Ct);

    Assert.Equal([new StageTime(IngestionStage.Split, 4, 4, 1)], times);
  }

  [Fact]
  public async Task GetStageTimesAsync_NothingFinished_Empty()
  {
    await AddAsync();

    IReadOnlyList<StageTime> times = await _reader.GetStageTimesAsync(StatsPeriod.EndingToday(_time.GetUtcNow(), 7, TimeZoneInfo.Utc), Ct);

    Assert.Empty(times);
  }

  [Fact]
  public void IanaIdOf_WindowsId_ConvertsToIana()
  {
    TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    Assert.Equal("Europe/Berlin", UploadStatsRepository.IanaIdOf(zone));
  }

  private async Task<IngestionJob> AddAsync()
  {
    IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), _file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, _time.GetUtcNow(), TestPrincipals.Alice);
    await _jobs.AddAsync(job, Ct);
    return job;
  }

  // The job must be the only one due and free.
  private async Task ClaimAsync(IngestionJob job)
  {
    Assert.Equal(job.Id, (await _jobs.ClaimAsync("w/0", Lease, Ct))?.Id);
  }

  private Task FinishAsync(params IngestionStage[] stages) => FinishAsync(TimeSpan.Zero, stages);

  // Each stage takes the same time.
  private async Task FinishAsync(TimeSpan each, params IngestionStage[] stages)
  {
    IngestionJob job = await AddAsync();
    await ClaimAsync(job);
    foreach (IngestionStage stage in stages)
    {
      _time.Advance(each);
      Assert.True(await _jobs.AdvanceAsync(job.Id, "w/0", stage, null, Lease, Ct));
    }

    // Leave nothing held for the next job's claim.
    if (stages[^1] != IngestionStage.Attach)
    {
      await _jobs.FailAsync(job.Id, "w/0", "stopped", null, Ct);
    }
  }

  private async Task FailAsync()
  {
    IngestionJob job = await AddAsync();
    await ClaimAsync(job);
    await _jobs.FailAsync(job.Id, "w/0", "IOException: broken", null, Ct);
  }
}