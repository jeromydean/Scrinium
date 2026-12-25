using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Ingestion.Tests;

// STOR-6: the Split stage stores thumbnails and page PDFs several at a time. The in-memory storage holds the PUTs.
public sealed class SplitStageUploadTests : IDisposable
{
  private static readonly RenditionKind[] Kinds = [RenditionKind.Thumbnail, RenditionKind.Page];

  private readonly IngestionHarness _harness = new();
  private readonly HeldCalls<string> _held = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose() => _harness.Dispose();

  [Fact]
  public async Task RunAsync_ManyPages_StoresEachRenditionUnderItsOwnKeyWithItsBytes()
  {
    IngestionJob job = await _harness.ClaimScanAsync(pages: 20);

    using (RenditionUploadGate gate = Gate(16))
    {
      Assert.Equal(StageOutcome.Advanced, await RunAsync(_harness, gate, job));
    }

    await AssertAllStoredAsync(job, pages: 20);
    Assert.Equal((int?)20, (await _harness.Db.SourceFiles.AsNoTracking().SingleAsync(Ct)).PageCount);
  }

  [Fact]
  public async Task RunAsync_MoreFilesThanTheLimit_StoresAsManyAtOnceAsTheLimitAndOpensNoOthers()
  {
    IngestionJob job = await _harness.ClaimScanAsync(pages: 5);
    _harness.Storage.HeldPuts = _held;
    int opened = 0;
    PageRenditions[] pages = Enumerable.Range(0, 5).Select(i => new PageRenditions(i, ".jpg", Open, Open)).ToArray();
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new RenderedPages(5, pages));

    using (RenditionUploadGate gate = Gate(3))
    {
      SplitStage stage = new(_harness.Db, _harness.Storage, new SourceFileRepository(_harness.Db), _harness.Jobs, splitter.Object, gate, Options.Create(new ProcessingOptions()));
      Task<StageOutcome> run = stage.RunAsync(job, IngestionHarness.Worker, Ct);
      await _held.WaitForStartedAsync(3, Ct);
      Assert.Equal((3, 3), (_held.Running, Volatile.Read(ref opened)));
      _held.ReleaseAll();

      Assert.Equal(StageOutcome.Advanced, await run);
    }

    Assert.Equal((3, 10), (_held.MaxRunning, opened));

    Task<Stream> Open(CancellationToken ct)
    {
      Interlocked.Increment(ref opened);
      return Task.FromResult<Stream>(new MemoryStream([1]));
    }
  }

  [Fact]
  public async Task RunAsync_TwoJobsWithOneGate_StayWithinTheLimitTogether()
  {
    using (IngestionHarness other = new())
    using (RenditionUploadGate gate = Gate(3))
    {
      IngestionJob job = await _harness.ClaimScanAsync(pages: 1);
      IngestionJob otherJob = await other.ClaimScanAsync(pages: 4);
      _harness.Storage.HeldPuts = _held;
      other.Storage.HeldPuts = _held;

      // One page is two files, so the other job, which alone could use three slots, gets one.
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      await _held.WaitForStartedAsync(2, Ct);
      Task<StageOutcome> otherRun = RunAsync(other, gate, otherJob);
      await _held.WaitForStartedAsync(1, Ct);
      _held.ReleaseAll();

      Assert.Equal([StageOutcome.Advanced, StageOutcome.Advanced], await Task.WhenAll(run, otherRun));
      Assert.Equal((3, 10), (_held.MaxRunning, _held.Started.Count));
    }
  }

  [Fact]
  public async Task RunAsync_OneUploadFails_ThrowsItsExceptionStopsTheOthersAndTheRetrySucceeds()
  {
    IngestionJob job = await _harness.ClaimScanAsync(pages: 5);
    _harness.Storage.HeldPuts = _held;
    HttpRequestException failure = new("The store answered 503.");

    using (RenditionUploadGate gate = Gate(3))
    {
      Task<StageOutcome> run = RunAsync(_harness, gate, job);
      await _held.WaitForStartedAsync(3, Ct);
      _held.Fail(_held.Started[1], failure);

      Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct)));
      Assert.Equal((0, 3), (_held.Running, _held.Started.Count));
      _harness.Db.ChangeTracker.Clear();
      Assert.Null((await _harness.Db.SourceFiles.AsNoTracking().SingleAsync(Ct)).PageCount);

      // Every slot was given back, so the retry can use them all.
      _harness.Storage.HeldPuts = null;
      Assert.Equal(StageOutcome.Advanced, await RunAsync(_harness, gate, job));
    }

    await AssertAllStoredAsync(job, pages: 5);
  }

  [Fact]
  public async Task RunAsync_WorkerStops_CancelsTheUploads()
  {
    IngestionJob job = await _harness.ClaimScanAsync(pages: 5);
    _harness.Storage.HeldPuts = _held;

    using (CancellationTokenSource stop = new())
    using (RenditionUploadGate gate = Gate(3))
    {
      Task<StageOutcome> run = _harness.CreateSplitStage(gate).RunAsync(job, IngestionHarness.Worker, stop.Token);
      await _held.WaitForStartedAsync(3, Ct);
      await stop.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    Assert.Equal((0, 3), (_held.Running, _held.Started.Count));
  }

  private static RenditionUploadGate Gate(int limit) => new(Options.Create(new ProcessingOptions { UploadConcurrency = limit }));

  private static Task<StageOutcome> RunAsync(IngestionHarness harness, RenditionUploadGate gate, IngestionJob job) =>
    harness.CreateSplitStage(gate).RunAsync(job, IngestionHarness.Worker, Ct);

  // The fake splitter's files are the kind (1 thumbnail, 2 page PDF) and the page index.
  private async Task AssertAllStoredAsync(IngestionJob job, int pages)
  {
    for (int page = 0; page < pages; page++)
    {
      for (int kind = 0; kind < Kinds.Length; kind++)
      {
        StoredBlob blob = await _harness.Storage.OpenBlobAsync(RenditionKeys.For(job.SourceFileId, page, Kinds[kind]), Ct)
          ?? throw new InvalidOperationException($"No {Kinds[kind]} of page {page}.");
        using (MemoryStream copy = new())
        {
          await blob.Content.CopyToAsync(copy, Ct);
          Assert.Equal([(byte)(kind + 1), (byte)page], copy.ToArray());
        }

        Assert.Equal(Kinds[kind] == RenditionKind.Page ? ContentTypes.Pdf : ContentTypes.Jpeg, blob.ContentType);
      }
    }
  }
}