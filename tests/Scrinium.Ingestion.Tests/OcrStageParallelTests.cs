using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Ingestion.Tests;

// ING-12: several pages are read by OCR at once. The fake OCR holds its pages, so the tests decide which finish when.
// While a stage runs, only the stage may use the harness's database context.
public sealed class OcrStageParallelTests : IDisposable
{
  private readonly IngestionHarness _harness = new();
  private readonly HeldCalls<int> _held = new();

  public OcrStageParallelTests()
  {
    _harness.Ocr.Held = _held;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose() => _harness.Dispose();

  [Fact]
  public async Task RunAsync_MorePagesThanTheLimit_ReadsAsManyAtOnceAsTheLimitAndNeverMore()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 7);

    using (OcrGate gate = Gate(3))
    {
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      await _held.WaitForStartedAsync(3, Ct);
      Assert.Equal(3, _held.Running);
      _held.ReleaseAll();

      Assert.Equal(StageOutcome.Advanced, await run);
    }

    Assert.Equal(3, _held.MaxRunning);
    Assert.Equal(Enumerable.Range(0, 7), _held.Started.Order());
    Assert.Equal(Enumerable.Range(0, 7).Select(FakePageOcr.TextOfPage), await TextsAsync());
  }

  [Fact]
  public async Task RunAsync_TwoJobsWithOneGate_StayWithinTheLimitTogether()
  {
    using (IngestionHarness other = new())
    using (OcrGate gate = Gate(3))
    {
      other.Ocr.Held = _held;
      IngestionJob job = await SplitScanAsync(_harness, pages: 2);
      IngestionJob otherJob = await SplitScanAsync(other, pages: 4);

      // Two slots go to the first job, so the second, which alone could use three, gets one.
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      await _held.WaitForStartedAsync(2, Ct);
      Task<StageOutcome> otherRun = RunAsync(other, gate, otherJob);
      await _held.WaitForStartedAsync(1, Ct);
      _held.ReleaseAll();

      Assert.Equal([StageOutcome.Advanced, StageOutcome.Advanced], await Task.WhenAll(run, otherRun));
      Assert.Equal(3, _held.MaxRunning);
      Assert.Equal(6, _held.Started.Count);
    }
  }

  [Fact]
  public async Task RunAsync_LimitOfOne_ReadsThePagesOneAfterAnother()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 3);

    using (OcrGate gate = Gate(1))
    {
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      for (int page = 0; page < 3; page++)
      {
        await _held.WaitForStartedAsync(1, Ct);
        _held.Release(page);
      }

      Assert.Equal(StageOutcome.Advanced, await run);
    }

    Assert.Equal(1, _held.MaxRunning);
    Assert.Equal([0, 1, 2], _held.Started);
  }

  [Fact]
  public async Task RunAsync_PagesFinishOutOfOrder_StoresEachUnderItsOwnIndexAndProgressOnlyGoesUp()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 3);
    List<(int Done, int Total)> progress = [];
    using (SemaphoreSlim reported = new(0))
    using (OcrGate gate = Gate(3))
    {
      Mock<IIngestionJobRepository> jobs = JobsHeld();
      jobs
        .Setup(j => j.ReportProgressAsync(job.Id, IngestionHarness.Worker, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
        .Callback((Identity _, string _, int done, int total, CancellationToken _) =>
        {
          progress.Add((done, total));
          reported.Release();
        })
        .ReturnsAsync(true);

      Task<StageOutcome> run = RunAsync(_harness, gate, job, jobs.Object);
      await _held.WaitForStartedAsync(3, Ct);
      foreach (int page in (int[])[2, 0, 1])
      {
        _held.Release(page);
        Assert.True(await reported.WaitAsync(TimeSpan.FromSeconds(30), Ct), $"Page {page} was not reported.");
      }

      Assert.Equal(StageOutcome.Advanced, await run);
    }

    Assert.Equal([(1, 3), (2, 3), (3, 3)], progress);
    Assert.Equal([2, 0, 1], _harness.LayerWriter.Calls.Select(c => (int)c.PagePdf[1]));
    Assert.Equal([FakePageOcr.TextOfPage(0), FakePageOcr.TextOfPage(1), FakePageOcr.TextOfPage(2)], await TextsAsync());
    Identity fileId = job.SourceFileId;
    for (int page = 0; page < 3; page++)
    {
      StoredBlob words = await _harness.Storage.OpenBlobAsync(OcrWordsKeys.For(fileId, page), Ct) ?? throw new InvalidOperationException("No words.");
      using (MemoryStream copy = new())
      {
        await words.Content.CopyToAsync(copy, Ct);
        Assert.Equal(FakePageOcr.TextOfPage(page), OcrWordsJson.Deserialize(copy.ToArray()).Text);
      }
    }
  }

  [Fact]
  public async Task ProcessNextAsync_OnePageFails_KeepsThePagesThatFinishAndTheRetryReadsOnlyTheRest()
  {
    _harness.Splitter.Pages = 3;
    IngestionPipeline pipeline = _harness.CreatePipeline(ocrOptions: new OcrOptions { Concurrency = 3 });
    await _harness.UploadAsync("scan.tif", contentType: ContentTypes.Tiff);

    Task<int> run = _harness.ProcessAllAsync(pipeline);
    await _held.WaitForStartedAsync(3, Ct);
    _held.Fail(1, new HttpRequestException("Tika answered 503."));
    _held.Release(0);
    _held.Release(2);
    await run;

    IngestionJob failed = await _harness.Db.IngestionJobs.AsNoTracking().SingleAsync(Ct);
    Assert.Equal((IngestionStage.Ocr, 1), (failed.Stage, failed.Attempts));
    Assert.Contains("Tika answered 503.", failed.LastError, StringComparison.Ordinal);
    Assert.Equal([0, 2], await _harness.Db.PageTexts.AsNoTracking().Select(t => t.SourceIndex).Order().ToListAsync(Ct));

    _harness.Ocr.Held = null;
    _harness.Ocr.Calls.Clear();
    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);

    Assert.Equal([[2, 1]], _harness.Ocr.Calls);
    Assert.Equal([FakePageOcr.TextOfPage(0), FakePageOcr.TextOfPage(1), FakePageOcr.TextOfPage(2)], await TextsAsync());
  }

  [Fact]
  public async Task RunAsync_APageHasFailed_StartsNoMorePages()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 6);
    _harness.Ocr.Held = null;
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        throw new HttpRequestException("Tika answered 503.");
      }
    };

    using (OcrGate gate = Gate(3))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => RunAsync(_harness, gate, job));
    }

    Assert.Equal([[2, 0], [2, 1]], _harness.Ocr.Calls);
  }

  [Fact]
  public async Task RunAsync_APageFailsWhileAnotherWaitsForItsSlot_DropsTheWaitingPage()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 2);

    using (OcrGate gate = Gate(2))
    using (await gate.EnterAsync(Ct))
    {
      // Another job holds the second slot for good, so the stage must not wait for it.
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      await _held.WaitForStartedAsync(1, Ct);
      _held.Fail(0, new HttpRequestException("Tika answered 503."));

      await Assert.ThrowsAsync<HttpRequestException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    Assert.Equal([0], _held.Started);
  }

  [Theory]
  [InlineData(0, 1)]
  [InlineData(1, 0)]
  public async Task ProcessNextAsync_OnePageBusyAndAnotherFails_CountsAnAttempt(int busyPage, int failingPage)
  {
    // Or a page that always fails could make its job wait for ever.
    IngestionPipeline pipeline = _harness.CreatePipeline(ocrOptions: new OcrOptions { Concurrency = 2 });
    await _harness.UploadAsync("scan.tif", contentType: ContentTypes.Tiff);

    Task<int> run = _harness.ProcessAllAsync(pipeline);
    await _held.WaitForStartedAsync(2, Ct);
    _held.Fail(busyPage, new ExtractorBusyException());
    _held.Fail(failingPage, new HttpRequestException("Tika answered 503."));
    await run;

    IngestionJob job = await _harness.Db.IngestionJobs.AsNoTracking().SingleAsync(Ct);
    Assert.Equal((IngestionStage.Ocr, 1), (job.Stage, job.Attempts));
  }

  [Fact]
  public async Task RunAsync_LeaseLost_CommitsNothingMoreAndLeavesNoPageRunning()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 5);
    Mock<IIngestionJobRepository> jobs = JobsHeld();
    jobs
      .Setup(j => j.ReportProgressAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(false);

    using (OcrGate gate = Gate(3))
    {
      Task<StageOutcome> run = RunAsync(_harness, gate, job, jobs.Object);
      await _held.WaitForStartedAsync(3, Ct);
      _held.Release(0);

      Assert.Equal(StageOutcome.LeaseLost, await run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    Assert.Equal((0, 3), (_held.Running, _held.Started.Count));
    Assert.Empty(await TextsAsync());
  }

  [Fact]
  public async Task RunAsync_WorkerStops_CancelsTheRunningPagesAndCommitsNothing()
  {
    IngestionJob job = await SplitScanAsync(_harness, pages: 5);

    using (CancellationTokenSource stop = new())
    using (OcrGate gate = Gate(3))
    {
      Task<StageOutcome> run = _harness.CreateOcrStage(gate).RunAsync(job, IngestionHarness.Worker, stop.Token);
      await _held.WaitForStartedAsync(3, Ct);
      await stop.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    Assert.Equal((0, 3), (_held.Running, _held.Started.Count));
    Assert.Empty(await TextsAsync());
  }

  [Fact]
  public async Task RunAsync_NoPageFinishesForABatch_RenewsTheLeaseAnyway()
  {
    // Pages may wait long for a slot that other jobs hold.
    IngestionJob job = await SplitScanAsync(_harness, pages: 2);
    TimerSignalTimeProvider time = new(IngestionHarness.Start);
    ProcessingOptions defaults = new();
    TaskCompletionSource renewed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Mock<IIngestionJobRepository> jobs = JobsHeld();
    jobs
      .Setup(j => j.RenewLeaseAsync(job.Id, IngestionHarness.Worker, defaults.LeaseDuration, It.IsAny<CancellationToken>()))
      .Callback(() => renewed.TrySetResult())
      .ReturnsAsync(true);

    using (OcrGate gate = Gate(2))
    {
      Task<StageOutcome> run = _harness.CreateOcrStage(gate, jobs.Object, time).RunAsync(job, IngestionHarness.Worker, Ct);
      await time.WaitForTimerAsync(Ct);
      Assert.False(renewed.Task.IsCompleted, "The lease is not due yet.");
      time.Advance(defaults.Ocr.BatchDurationFor(defaults.LeaseDuration));
      await renewed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
      _held.ReleaseAll();

      Assert.Equal(StageOutcome.Advanced, await run);
    }

    Assert.Equal(2, (await TextsAsync()).Count);
  }

  // A job repository in which this worker keeps its lease.
  private static Mock<IIngestionJobRepository> JobsHeld()
  {
    Mock<IIngestionJobRepository> jobs = new();
    jobs.Setup(j => j.ReportProgressAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    jobs.Setup(j => j.RenewLeaseAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    jobs
      .Setup(j => j.AdvanceAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<IngestionStage>(), It.IsAny<string?>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(true);
    return jobs;
  }

  private static OcrGate Gate(int limit) => new(Options.Create(new ProcessingOptions { Ocr = new OcrOptions { Concurrency = limit } }));

  private static Task<StageOutcome> RunAsync(IngestionHarness harness, OcrGate gate, IngestionJob job, IIngestionJobRepository? jobs = null) =>
    harness.CreateOcrStage(gate, jobs).RunAsync(job, IngestionHarness.Worker, Ct);

  // A scan whose pages are split and stored, ready for the Ocr stage.
  private static async Task<IngestionJob> SplitScanAsync(IngestionHarness harness, int pages)
  {
    IngestionJob job = await harness.ClaimScanAsync(pages);
    using (RenditionUploadGate gate = new(Options.Create(new ProcessingOptions())))
    {
      Assert.Equal(StageOutcome.Advanced, await harness.CreateSplitStage(gate).RunAsync(job, IngestionHarness.Worker, Ct));
    }

    harness.Db.ChangeTracker.Clear();
    return job;
  }

  private async Task<List<string>> TextsAsync()
  {
    _harness.Db.ChangeTracker.Clear();
    return await _harness.Db.PageTexts.OrderBy(t => t.SourceIndex).Select(t => t.Text).ToListAsync(Ct);
  }
}