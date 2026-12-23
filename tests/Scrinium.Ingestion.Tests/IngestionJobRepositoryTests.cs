using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project has the SQLite provider. On SQLite ClaimAsync takes the plain
// read-then-update path; its PostgreSQL statement (SKIP LOCKED) is covered by IngestionJobClaimTests in
// tests/Scrinium.Containers.Tests.
public sealed class IngestionJobRepositoryTests : IDisposable
{
  private const string WorkerA = "host-a/1";
  private const string WorkerB = "host-b/1";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly FakeTimeProvider _time = new(Now);
  private readonly IngestionJobRepository _repository;
  private readonly SourceFile _file;

  public IngestionJobRepositoryTests()
  {
    _repository = new IngestionJobRepository(Db, _time);
    _file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength));
    Db.SourceFiles.Add(_file);
    Db.SaveChanges();
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task AddAsync_Job_CanBeReadBack()
  {
    IngestionJob job = await AddJobAsync(Now);

    Db.ChangeTracker.Clear();
    IngestionJob? read = await _repository.GetByIdAsync(job.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(read);
    Assert.Equal((job.SourceFileId, job.BundleId, true, IngestionStage.Split), (read.SourceFileId, read.BundleId, read.OwnsSourceFile, read.Stage));
    Assert.Equal((Now, TestPrincipals.Alice), (read.UploadedAt, read.UploadedBy));
  }

  [Fact]
  public async Task GetByIdAsync_UnknownId_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ClaimAsync_DueJobs_TakesTheOneDueLongestAndLocksIt()
  {
    await AddJobAsync(Now.AddMinutes(-1));
    IngestionJob oldest = await AddJobAsync(Now.AddMinutes(-3));

    IngestionJob? claimed = await ClaimAsync(WorkerA);

    Assert.Equal(oldest.Id, claimed?.Id);
    Assert.Equal((WorkerA, (Now + Lease).UtcDateTime), (claimed?.LockedBy, claimed?.LockedUntil));
  }

  [Fact]
  public async Task ClaimAsync_NoJob_ReturnsNull()
  {
    Assert.Null(await ClaimAsync(WorkerA));
  }

  [Fact]
  public async Task ClaimAsync_LeaseRanOut_TakesItOverAndRecordsLeaseLost()
  {
    IngestionJob job = await AddJobAsync(Now.AddMinutes(-1));
    await ClaimAsync(WorkerA);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));

    IngestionJob? claimed = await ClaimAsync(WorkerB);

    Assert.Equal((job.Id, WorkerB), (claimed?.Id, claimed?.LockedBy));
    IngestionJobEvent lost = Assert.Single(await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken), e => e.Kind == IngestionJobEventKind.LeaseLost);
    Assert.Equal((IngestionStage.Split, IngestionJobRepository.LeaseLostDetail, _time.GetUtcNow().UtcDateTime), (lost.Stage, lost.Detail, lost.At));
  }

  [Fact]
  public async Task ClaimAsync_JobNobodyHeld_RecordsNoLeaseLost()
  {
    IngestionJob job = await AddJobAsync(Now.AddMinutes(-1));

    await ClaimAsync(WorkerA);

    Assert.DoesNotContain(await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken), e => e.Kind == IngestionJobEventKind.LeaseLost);
  }

  [Fact]
  public async Task ClaimAsync_JobNotDueYet_IsSkipped()
  {
    await AddJobAsync(Now.AddSeconds(1));

    Assert.Null(await ClaimAsync(WorkerA));
  }

  [Fact]
  public async Task ClaimAsync_JobWithALiveLease_IsSkipped()
  {
    await AddJobAsync(Now);
    Assert.NotNull(await ClaimAsync(WorkerA));

    Assert.Null(await ClaimAsync(WorkerB));
  }

  [Fact]
  public async Task ClaimAsync_LeaseExpired_AnotherWorkerTakesTheJob()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    _time.Advance(Lease + TimeSpan.FromSeconds(1));

    IngestionJob? taken = await ClaimAsync(WorkerB);

    Assert.Equal((job.Id, WorkerB), (taken?.Id, taken?.LockedBy));
  }

  [Theory]
  [InlineData(IngestionStage.Done)]
  [InlineData(IngestionStage.Failed)]
  public async Task ClaimAsync_FinishedJob_IsSkipped(IngestionStage finished)
  {
    IngestionJob job = await AddJobAsync(Now);
    await FinishAsync(job, finished);
    _time.Advance(TimeSpan.FromHours(1));

    Assert.Null(await ClaimAsync(WorkerA));
  }

  [Fact]
  public async Task ClaimAsync_ZeroLease_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.ClaimAsync(WorkerA, TimeSpan.Zero, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AdvanceAsync_HeldJob_MovesItResetsAttemptsAndRenewsTheLease()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    await _repository.RetryLaterAsync(job.Id, WorkerA, "flaky", Now.UtcDateTime, TestContext.Current.CancellationToken);
    await ClaimAsync(WorkerA);
    _time.Advance(TimeSpan.FromMinutes(3));

    bool advanced = await _repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Split, null, Lease, TestContext.Current.CancellationToken);

    IngestionJob read = await ReadAsync(job.Id);
    Assert.True(advanced);
    Assert.Equal((IngestionStage.Extract, 0, WorkerA), (read.Stage, read.Attempts, read.LockedBy));
    Assert.Equal(_time.GetUtcNow().UtcDateTime + Lease, read.LockedUntil);
  }

  [Fact]
  public async Task AdvanceAsync_ToDone_ReleasesTheJob()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.True(await _repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Attach, null, Lease, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal(IngestionStage.Done, read.Stage);
    Assert.Null(read.LockedBy);
    Assert.Null(read.LockedUntil);
  }

  [Fact]
  public async Task AdvanceAsync_JobHeldByAnotherWorker_ChangesNothing()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    bool advanced = await _repository.AdvanceAsync(job.Id, WorkerB, IngestionStage.Split, null, Lease, TestContext.Current.CancellationToken);

    Assert.False(advanced);
    Assert.Equal((IngestionStage.Split, WorkerA), ((await ReadAsync(job.Id)).Stage, (await ReadAsync(job.Id)).LockedBy));
  }

  [Fact]
  public async Task AdvanceAsync_FinishedStage_ThrowsArgumentException()
  {
    IngestionJob job = await AddJobAsync(Now);

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Failed, null, Lease, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RetryLaterAsync_HeldJob_CountsTheAttemptStoresTheErrorAndReleasesUntilTheGivenTime()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    DateTime due = Now.UtcDateTime.AddSeconds(20);
    string longError = new('x', IngestionJob.MaxErrorLength + 50);

    Assert.True(await _repository.RetryLaterAsync(job.Id, WorkerA, longError, due, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal((IngestionStage.Split, 1, due), (read.Stage, read.Attempts, read.NotBefore));
    Assert.Equal(IngestionJob.MaxErrorLength, read.LastError?.Length);
    Assert.Null(read.LockedBy);
  }

  [Fact]
  public async Task DeferAsync_HeldJob_MovesTheDueTimeWithoutCountingAnAttempt()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    DateTime due = Now.UtcDateTime.AddSeconds(5);

    Assert.True(await _repository.DeferAsync(job.Id, WorkerA, due, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal((0, due), (read.Attempts, read.NotBefore));
    Assert.Null(read.LockedBy);
  }

  [Fact]
  public async Task FailAsync_HeldJob_FailsItWithTheReasonAndReleasesIt()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.True(await _repository.FailAsync(job.Id, WorkerA, "IngestionRejectedException: no pages", "No pages.", TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal((IngestionStage.Failed, "No pages.", "IngestionRejectedException: no pages"), (read.Stage, read.RejectionReason, read.LastError));
    Assert.Null(read.LockedBy);
  }

  [Fact]
  public async Task FailAsync_JobHeldByAnotherWorker_ChangesNothing()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.False(await _repository.FailAsync(job.Id, WorkerB, "late", null, TestContext.Current.CancellationToken));

    Assert.Equal(IngestionStage.Split, (await ReadAsync(job.Id)).Stage);
  }

  [Fact]
  public async Task HasUnfinishedForBundleAsync_UnfinishedFinishedAndExceptedJobs_CountsOnlyOtherUnfinishedOnes()
  {
    IngestionJob unfinished = await AddJobAsync(Now);
    // Due earlier, so FinishAsync claims it rather than the unfinished one.
    IngestionJob done = await AddJobAsync(Now.AddMinutes(-1), unfinished.BundleId);
    await FinishAsync(done, IngestionStage.Done);
    Identity otherBundle = Identity.FromGuid(Guid.NewGuid());

    Assert.True(await _repository.HasUnfinishedForBundleAsync(unfinished.BundleId, ct: TestContext.Current.CancellationToken));
    Assert.False(await _repository.HasUnfinishedForBundleAsync(unfinished.BundleId, unfinished.Id, TestContext.Current.CancellationToken));
    Assert.False(await _repository.HasUnfinishedForBundleAsync(otherBundle, ct: TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task HasUnfinishedForSourceFileAsync_UnfinishedAndExceptedJobs_CountsOnlyOtherUnfinishedOnes()
  {
    IngestionJob unfinished = await AddJobAsync(Now);

    Assert.True(await _repository.HasUnfinishedForSourceFileAsync(_file.Id, ct: TestContext.Current.CancellationToken));
    Assert.False(await _repository.HasUnfinishedForSourceFileAsync(_file.Id, unfinished.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_Job_RecordsItsReceipt()
  {
    IngestionJob job = await AddJobAsync(Now);

    IngestionJobEvent received = Assert.Single(await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken));
    Assert.Equal((IngestionJobEventKind.Received, Now.UtcDateTime, (IngestionStage?)null), (received.Kind, received.At, received.Stage));
  }

  [Fact]
  public async Task AdvanceAsync_HeldJob_RecordsTheFinishedStageWithItsDetailAndClearsProgress()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    await _repository.ReportProgressAsync(job.Id, WorkerA, 1, 2, TestContext.Current.CancellationToken);

    await _repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Split, "2 pages", Lease, TestContext.Current.CancellationToken);

    IngestionJobEvent finished = (await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken))[^1];
    Assert.Equal((IngestionJobEventKind.StageFinished, (IngestionStage?)IngestionStage.Split, "2 pages"), (finished.Kind, finished.Stage, finished.Detail));
    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal(((int?)null, (int?)null), (read.ProgressDone, read.ProgressTotal));
  }

  [Fact]
  public async Task AdvanceAsync_LeaseLost_RecordsNothing()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    await _repository.AdvanceAsync(job.Id, WorkerB, IngestionStage.Split, "2 pages", Lease, TestContext.Current.CancellationToken);

    Assert.Single(await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReportProgressAsync_HeldJob_StoresIt()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.True(await _repository.ReportProgressAsync(job.Id, WorkerA, 15, 38, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal(((int?)15, (int?)38), (read.ProgressDone, read.ProgressTotal));
  }

  [Fact]
  public async Task ReportProgressAsync_JobHeldByAnotherWorker_ReturnsFalse()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.False(await _repository.ReportProgressAsync(job.Id, WorkerB, 1, 2, TestContext.Current.CancellationToken));
    Assert.Null((await ReadAsync(job.Id)).ProgressDone);
  }

  [Theory]
  [InlineData(-1, 2)]
  [InlineData(3, 2)]
  public async Task ReportProgressAsync_BadCounts_ThrowsArgumentOutOfRangeException(int done, int total)
  {
    IngestionJob job = await AddJobAsync(Now);

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.ReportProgressAsync(job.Id, WorkerA, done, total, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RenewLeaseAsync_HeldJob_ExtendsTheLeaseAndKeepsTheStage()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);
    _time.Advance(TimeSpan.FromMinutes(4));

    Assert.True(await _repository.RenewLeaseAsync(job.Id, WorkerA, Lease, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal((IngestionStage.Split, _time.GetUtcNow().UtcDateTime + Lease), (read.Stage, read.LockedUntil));
    Assert.Single(await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RenewLeaseAsync_JobHeldByAnotherWorker_ReturnsFalse()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    Assert.False(await _repository.RenewLeaseAsync(job.Id, WorkerB, Lease, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FailAsync_HeldJob_RemembersTheStageAndRecordsTheReason()
  {
    IngestionJob job = await AddJobAsync(Now);
    await ClaimAsync(WorkerA);

    await _repository.FailAsync(job.Id, WorkerA, "IOException: disk", "Damaged PDF.", TestContext.Current.CancellationToken);

    Assert.Equal((IngestionStage?)IngestionStage.Split, (await ReadAsync(job.Id)).FailedStage);
    IngestionJobEvent failed = (await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken))[^1];
    Assert.Equal((IngestionJobEventKind.Failed, (IngestionStage?)IngestionStage.Split, "Damaged PDF."), (failed.Kind, failed.Stage, failed.Detail));
  }

  [Fact]
  public async Task RestartAsync_FailedJob_StartsItAgainAndRecordsIt()
  {
    IngestionJob job = await AddJobAsync(Now);
    await FinishAsync(job, IngestionStage.Failed);
    _time.Advance(TimeSpan.FromMinutes(1));

    Assert.True(await _repository.RestartAsync(job.Id, ownsSourceFile: false, IngestionStage.Attach, TestContext.Current.CancellationToken));

    IngestionJob read = await ReadAsync(job.Id);
    Assert.Equal((IngestionStage.Attach, false, 0, (string?)null, (IngestionStage?)null), (read.Stage, read.OwnsSourceFile, read.Attempts, read.LastError, read.FailedStage));
    Assert.Equal(_time.GetUtcNow().UtcDateTime, read.NotBefore);
    Assert.Equal(IngestionJobEventKind.Restarted, (await _repository.GetEventsAsync(job.Id, TestContext.Current.CancellationToken))[^1].Kind);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task RestartAsync_JobNotFailed_ReturnsFalse(bool done)
  {
    IngestionJob job = await AddJobAsync(Now);
    if (done)
    {
      await FinishAsync(job, IngestionStage.Done);
    }

    Assert.False(await _repository.RestartAsync(job.Id, true, IngestionStage.Split, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(IngestionStage.Done)]
  [InlineData(IngestionStage.Failed)]
  public async Task RestartAsync_FinishedStage_ThrowsArgumentException(IngestionStage stage)
  {
    IngestionJob job = await AddJobAsync(Now);

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.RestartAsync(job.Id, true, stage, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<IngestionJob> AddJobAsync(DateTimeOffset due, Identity? bundleId = null)
  {
    IngestionJob job = IngestionJob.Create(Identity.FromGuid(Guid.NewGuid()), _file.Id, bundleId ?? Identity.FromGuid(Guid.NewGuid()), ownsSourceFile: true, ContentTypes.Pdf, due, TestPrincipals.Alice);
    await _repository.AddAsync(job, TestContext.Current.CancellationToken);
    return job;
  }

  private async Task<IngestionJob?> ClaimAsync(string worker) =>
    await _repository.ClaimAsync(worker, Lease, TestContext.Current.CancellationToken);

  private async Task FinishAsync(IngestionJob job, IngestionStage finished)
  {
    Assert.Equal(job.Id, (await ClaimAsync(WorkerA))?.Id);
    bool changed = finished == IngestionStage.Done
      ? await _repository.AdvanceAsync(job.Id, WorkerA, IngestionStage.Attach, null, Lease, TestContext.Current.CancellationToken)
      : await _repository.FailAsync(job.Id, WorkerA, "broken", null, TestContext.Current.CancellationToken);
    Assert.True(changed);
  }

  private async Task<IngestionJob> ReadAsync(Identity id)
  {
    Db.ChangeTracker.Clear();
    return await Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == id, TestContext.Current.CancellationToken);
  }
}