using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1 slice 3: the processing queue, stuck jobs and failures by reason, on SQLite.
public sealed class ProcessingQueueRepositoryTests : IDisposable
{
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly IngestionJobRepository _jobs;
  private readonly ProcessingQueueRepository _reader;
  private readonly SourceFile _file;

  public ProcessingQueueRepositoryTests()
  {
    _jobs = new IngestionJobRepository(_database.Context, _time);
    _reader = new ProcessingQueueRepository(_database.Context);
    _file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "secret-name.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength));
    _database.Context.SourceFiles.Add(_file);
    _database.Context.SaveChanges();
  }

  public void Dispose() => _database.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private DateTime Now => _time.GetUtcNow().UtcDateTime;

  [Fact]
  public async Task GetAsync_Jobs_CountsWaitingRunningAndBackingOffPerStage()
  {
    IngestionJob running = await AddAsync();
    await ClaimSpecificAsync(running, "host-1/0");
    IngestionJob backingOff = await AddAsync();
    await ClaimSpecificAsync(backingOff, "host-1/1");
    await _jobs.RetryLaterAsync(backingOff.Id, "host-1/1", "Timeout", Now.AddMinutes(5), Ct);
    await AddAsync();

    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    StageBacklog split = Assert.Single(queue.Stages, s => s.Stage == IngestionStage.Split);
    Assert.Equal((1, 1, 1), (split.Waiting, split.Running, split.BackingOff));
    Assert.DoesNotContain(queue.Stages, s => s.Stage is IngestionStage.Done or IngestionStage.Failed);
    Assert.Equal([new InstanceJobs("host-1", 1)], queue.RunningByInstance);
  }

  [Fact]
  public async Task GetAsync_Empty_ReportsNothing()
  {
    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    Assert.Equal((0, 0, 0, (DateTime?)null), (queue.Waiting, queue.Running, queue.BackingOff, queue.OldestWaitingSince));
    Assert.Empty(queue.Stuck);
    Assert.Empty(queue.Failures);
  }

  [Theory]
  [InlineData(15, false)]
  [InlineData(16, true)]
  public async Task GetAsync_JobWaiting_StuckPastTheWaitThreshold(int waitedMinutes, bool expected)
  {
    IngestionJob job = await AddAsync();
    _time.Advance(TimeSpan.FromMinutes(waitedMinutes));

    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    Assert.Equal(Start.UtcDateTime, queue.OldestWaitingSince);
    Assert.Equal(expected, queue.Stuck.Any(s => s.JobId == job.Id));
  }

  [Fact]
  public async Task GetAsync_TwoLeaseLosses_StuckSinceTheFirst()
  {
    IngestionJob job = await AddAsync();
    await _jobs.ClaimAsync("a/0", Lease, Ct);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    DateTime firstLoss = Now;
    await _jobs.ClaimAsync("b/0", Lease, Ct);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    await _jobs.ClaimAsync("c/0", Lease, Ct);

    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    StuckJob stuck = Assert.Single(queue.Stuck);
    Assert.Equal((job.Id, 2, firstLoss, (DateTime?)null), (stuck.JobId, stuck.LeaseLosses, stuck.StuckSince, stuck.WaitingSince));
  }

  [Fact]
  public async Task GetAsync_LeaseLossesBeforeARestart_AreNotCounted()
  {
    IngestionJob job = await AddAsync();
    await _jobs.ClaimAsync("a/0", Lease, Ct);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    await _jobs.ClaimAsync("b/0", Lease, Ct);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));
    await _jobs.ClaimAsync("c/0", Lease, Ct);
    await _jobs.FailAsync(job.Id, "c/0", "broken", null, Ct);
    await _jobs.RestartAsync(job.Id, true, IngestionStage.Split, Ct);
    await _jobs.ClaimAsync("d/0", Lease, Ct);

    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    Assert.Empty(queue.Stuck);
  }

  [Fact]
  public async Task GetAsync_Failures_GroupedByStageAndReasonForSevenDaysAndCountedForTheLastHour()
  {
    await FailAsync("Timeout after 1000 ms on \"secret-name.pdf\"");
    _time.Advance(TimeSpan.FromDays(8));
    await FailAsync("Timeout after 1000 ms");
    await FailAsync("Timeout after 2000 ms");
    await AddAsync();

    ProcessingBacklog queue = await _reader.GetAsync(Now, new HealthThresholds(), Ct);

    FailureGroup group = Assert.Single(queue.Failures);
    Assert.Equal((IngestionStage.Split, "IOException: Timeout after <n> ms", 2), (group.Stage, group.Key, group.Count));
    Assert.Equal((3, 2, (DateTime?)Now), (queue.UploadsLastHour, queue.FailedLastHour, queue.FirstFailureLastHour));
  }

  [Theory]
  [InlineData("host-1/3", "host-1")]
  [InlineData("worker", "worker")]
  [InlineData("a/b/2", "a/b")]
  public void InstanceOf_LeaseHolder_DropsTheSlot(string lockedBy, string expected)
  {
    Assert.Equal(expected, ProcessingQueueRepository.InstanceOf(lockedBy));
  }

  private async Task<IngestionJob> AddAsync()
  {
    IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), _file.Id, Identity.FromGuid(Guid.NewGuid()), true, ContentTypes.Pdf, _time.GetUtcNow(), TestPrincipals.Alice);
    await _jobs.AddAsync(job, Ct);
    return job;
  }

  // The job must be the only one due and free.
  private async Task ClaimSpecificAsync(IngestionJob job, string worker)
  {
    Assert.Equal(job.Id, (await _jobs.ClaimAsync(worker, Lease, Ct))?.Id);
  }

  private async Task FailAsync(string error)
  {
    IngestionJob job = await AddAsync();
    await ClaimSpecificAsync(job, "f/0");
    await _jobs.FailAsync(job.Id, "f/0", "IOException: " + error, null, Ct);
  }
}