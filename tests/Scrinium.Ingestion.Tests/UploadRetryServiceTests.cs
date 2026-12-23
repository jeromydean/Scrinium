using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Uploads;

namespace Scrinium.Ingestion.Tests;

public sealed class UploadRetryServiceTests : IDisposable
{
  private static readonly byte[] DocxBytes = Encoding.ASCII.GetBytes("PK\u0003\u0004 synthetic docx");
  private static readonly string[] AliceTokens = ["user_alice", "dept_records"];
  private static readonly string[] BobTokens = ["user_bob", "dept_records"];
  private static readonly string[] StrangerTokens = ["user_eve"];

  private readonly IngestionHarness _harness = new();

  private UploadRetryService Service => new(_harness.Db, _harness.Jobs, new SourceFileRepository(_harness.Db), NullLogger<UploadRetryService>.Instance);

  [Fact]
  public async Task RetryAsync_RejectedConversion_StartsAgainAndFinishesInTheSameBundle()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();

    UploadRetryOutcome outcome = await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice);
    await _harness.ProcessAllAsync();

    Assert.Equal(UploadRetryOutcome.Restarted, outcome);
    IngestionJob job = await JobAsync();
    Assert.Equal((IngestionStage.Done, (string?)null, (IngestionStage?)null), (job.Stage, job.RejectionReason, job.FailedStage));
    Assert.Equal(FakeDocumentSplitter.PageCount, await _harness.Db.Sheets.CountAsync(s => s.BundleId == accepted.BundleId, TestContext.Current.CancellationToken));
    Assert.All(await _harness.Db.SourceFiles.ToListAsync(TestContext.Current.CancellationToken), f => Assert.Equal(SourceFileStatus.Ready, f.Status));
    IReadOnlyList<IngestionJobEvent> events = await _harness.Jobs.GetEventsAsync(accepted.JobId, TestContext.Current.CancellationToken);
    Assert.Equal(
      [IngestionJobEventKind.Received, IngestionJobEventKind.Failed, IngestionJobEventKind.Restarted],
      events.Take(3).Select(e => e.Kind));
  }

  [Fact]
  public async Task RetryAsync_Restart_ResetsTheJobAndReopensTheFile()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();
    _harness.Time.Advance(TimeSpan.FromMinutes(5));

    await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice);

    IngestionJob job = await JobAsync();
    Assert.Equal((IngestionStage.Convert, true, 0, (string?)null), (job.Stage, job.OwnsSourceFile, job.Attempts, job.LastError));
    Assert.Equal(_harness.Time.GetUtcNow().UtcDateTime, job.NotBefore);
    Assert.Equal(SourceFileStatus.Pending, (await _harness.Db.SourceFiles.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Status);
  }

  [Fact]
  public async Task RetryAsync_FailedAfterConversion_SkipsConvertAndReopensTheConversion()
  {
    // The first split rejects the conversion; later ones work.
    int calls = 0;
    Mock<IDocumentSplitter> splitter = new();
    splitter.Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .Returns((Stream s, string n, RenderRequest r, CancellationToken c) => ++calls == 1
        ? Task.FromException<RenderedPages>(new IngestionRejectedException("Damaged PDF."))
        : _harness.Splitter.RenderAsync(s, n, r, c));
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", tokens: AliceTokens, content: DocxBytes, contentType: ContentTypes.Docx);
    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));
    Assert.Equal(SourceFileStatus.Failed, (await _harness.Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken)).Status);

    await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice);

    Assert.Equal(IngestionStage.Split, (await JobAsync()).Stage);
    Assert.All(await _harness.Db.SourceFiles.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken), f => Assert.Equal(SourceFileStatus.Pending, f.Status));
    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));
    Assert.Equal(IngestionStage.Done, (await JobAsync()).Stage);
    Assert.Single(_harness.Converter.Calls);
  }

  [Fact]
  public async Task RetryAsync_TwoUploadsOfOneFailedFile_TheFirstRetriedProcessesItAndTheOtherWaits()
  {
    _harness.Converter.Failures.Enqueue(new IngestionRejectedException("No."));
    IngestionAccepted first = await _harness.UploadAsync("Report.docx", tokens: AliceTokens, content: DocxBytes, contentType: ContentTypes.Docx);
    IngestionAccepted second = await _harness.UploadAsync("Report.docx", tokens: AliceTokens, content: DocxBytes, contentType: ContentTypes.Docx);
    await _harness.ProcessAllAsync();
    Assert.All(await _harness.Db.IngestionJobs.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken), j => Assert.Equal(IngestionStage.Failed, j.Stage));

    await RetryAsync(second, AliceTokens, TestPrincipals.Alice);
    await RetryAsync(first, AliceTokens, TestPrincipals.Alice);

    IngestionJob firstJob = await JobAsync(first);
    IngestionJob secondJob = await JobAsync(second);
    Assert.Equal((true, IngestionStage.Convert), (secondJob.OwnsSourceFile, secondJob.Stage));
    Assert.Equal((false, IngestionStage.Attach), (firstJob.OwnsSourceFile, firstJob.Stage));
    for (int i = 0; i < 3; i++)
    {
      await _harness.ProcessAllAsync();
      _harness.Time.Advance(IngestionRetry.WaitForSourceFile);
    }

    Assert.Equal((IngestionStage.Done, IngestionStage.Done), ((await JobAsync(first)).Stage, (await JobAsync(second)).Stage));
  }

  [Fact]
  public async Task RetryAsync_FailedJobWhoseFileIsStillPendingAndUnowned_TakesTheFileOver()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf", tokens: AliceTokens);
    Assert.NotNull(await _harness.Jobs.ClaimAsync(IngestionHarness.Worker, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
    await _harness.Jobs.FailAsync(accepted.JobId, IngestionHarness.Worker, "lost", null, TestContext.Current.CancellationToken);

    await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice);

    Assert.Equal((true, IngestionStage.Split), ((await JobAsync()).OwnsSourceFile, (await JobAsync()).Stage));
  }

  [Fact]
  public async Task RetryAsync_SomeoneElseWhoMaySeeIt_IsForbidden()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();

    Assert.Equal(UploadRetryOutcome.Forbidden, await RetryAsync(accepted, BobTokens, TestPrincipals.Bob));
    Assert.Equal(IngestionStage.Failed, (await JobAsync()).Stage);
  }

  [Fact]
  public async Task RetryAsync_SomeoneWhoMayNotSeeIt_IsNotFound()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();

    Assert.Equal(UploadRetryOutcome.NotFound, await RetryAsync(accepted, StrangerTokens, TestPrincipals.Carol));
  }

  [Fact]
  public async Task RetryAsync_UploadStillProcessing_IsNotFailed()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf", tokens: AliceTokens);

    Assert.Equal(UploadRetryOutcome.NotFailed, await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice));
  }

  [Fact]
  public async Task RetryAsync_SecondRetry_IsNotFailed()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();
    await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice);

    Assert.Equal(UploadRetryOutcome.NotFailed, await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice));
  }

  [Fact]
  public async Task RetryAsync_BundleGone_ReportsItAndChangesNothing()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();
    Bundle bundle = await _harness.Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    await new BundleRepository(_harness.Db).DeleteAsync(bundle, TestContext.Current.CancellationToken);

    Assert.Equal(UploadRetryOutcome.BundleGone, await RetryAsync(accepted, AliceTokens, TestPrincipals.Alice));
    Assert.Equal(IngestionStage.Failed, (await JobAsync()).Stage);
  }

  [Fact]
  public async Task RetryAsync_SomeoneElseWhoMayRetryAll_RestartsIt()
  {
    IngestionAccepted accepted = await UploadRejectedDocxAsync();

    Assert.Equal(UploadRetryOutcome.Restarted, await RetryAsync(accepted, ["user_admin"], TestPrincipals.Bob, mayRetryAll: true, seesAll: true));
    Assert.NotEqual(IngestionStage.Failed, (await JobAsync()).Stage);
  }

  [Fact]
  public async Task RetryAsync_NullViewer_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => Service.RetryAsync(Core.ValueObjects.Identity.FromGuid(Guid.NewGuid()), null!, false, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _harness.Dispose();

  private async Task<IngestionAccepted> UploadRejectedDocxAsync()
  {
    _harness.Converter.Failures.Enqueue(new IngestionRejectedException("Password-protected files are not accepted."));
    IngestionAccepted accepted = await _harness.UploadAsync("Report.docx", tokens: AliceTokens, content: DocxBytes, contentType: ContentTypes.Docx);
    await _harness.ProcessAllAsync();
    return accepted;
  }

  private async Task<UploadRetryOutcome> RetryAsync(IngestionAccepted accepted, string[] tokens, Core.ValueObjects.Identity caller, bool mayRetryAll = false, bool seesAll = false)
  {
    UploadRetryOutcome outcome = await Service.RetryAsync(accepted.JobId, new UploadViewer(caller, tokens, seesAll), mayRetryAll, TestContext.Current.CancellationToken);
    _harness.Db.ChangeTracker.Clear();
    return outcome;
  }

  private async Task<IngestionJob> JobAsync(IngestionAccepted? accepted = null)
  {
    _harness.Db.ChangeTracker.Clear();
    return accepted is null
      ? await _harness.Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)
      : await _harness.Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == accepted.JobId, TestContext.Current.CancellationToken);
  }
}