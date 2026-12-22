using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Ingestion.Tests;

// RENDER-1 over SQLite: a file is ingested with the fake splitter, then a missing rendition is requested
// and the processor renders it.
public sealed class RenditionRequestProcessorTests : IDisposable
{
  private const string Worker = IngestionHarness.Worker;

  private readonly IngestionHarness _harness = new();

  private ScriniumDbContext Db => _harness.Db;

  private RenditionRequestRepository Requests => new(Db, _harness.Time);

  [Fact]
  public async Task ProcessNextAsync_NoRequest_ReturnsFalse()
  {
    Assert.False(await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_PreviewRequested_StoresThePreviewAndDeletesTheRequest()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 1, RenditionKind.Preview, TestContext.Current.CancellationToken);

    Assert.True(await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken));

    Assert.Contains((RenditionKeys.For(fileId, 1, RenditionKind.Preview), ContentTypes.Jpeg), _harness.Storage.Puts);
    Assert.DoesNotContain(RenditionKeys.For(fileId, 0, RenditionKind.Preview), _harness.Storage.Keys);
    Assert.False(await Db.RenditionRequests.AnyAsync(TestContext.Current.CancellationToken));
    RenderRequest asked = _harness.Splitter.Requests[^1];
    Assert.Equal(new RenderRequest([1], [RenditionKind.Preview]), asked);
  }

  [Theory]
  [InlineData(RenditionKind.Thumbnail)]
  [InlineData(RenditionKind.Page)]
  public async Task ProcessNextAsync_DeletedRendition_IsRenderedAgain(RenditionKind kind)
  {
    Identity fileId = await IngestAsync();
    string key = RenditionKeys.For(fileId, 0, kind);
    _harness.Storage.Lose(key);
    await Requests.AddIfMissingAsync(fileId, 0, kind, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Contains(key, _harness.Storage.Keys);
    Assert.False(await Db.RenditionRequests.AnyAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_SeveralRequestsOfOneFile_RendersThemInOneCall()
  {
    Identity fileId = await IngestAsync();
    int before = _harness.Splitter.Requests.Count;
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    await Requests.AddIfMissingAsync(fileId, 1, RenditionKind.Preview, TestContext.Current.CancellationToken);
    await Requests.AddIfMissingAsync(fileId, 1, RenditionKind.Thumbnail, TestContext.Current.CancellationToken);

    Assert.True(await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken));

    Assert.Equal(before + 1, _harness.Splitter.Requests.Count);
    Assert.Contains(RenditionKeys.For(fileId, 0, RenditionKind.Preview), _harness.Storage.Keys);
    Assert.Contains(RenditionKeys.For(fileId, 1, RenditionKind.Preview), _harness.Storage.Keys);
    Assert.False(await Db.RenditionRequests.AnyAsync(TestContext.Current.CancellationToken));
    Assert.False(await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_TransientFailure_RetriesAfterTheBackoff()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .SetupSequence(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new RenderFailedException("renderer crashed"))
      .ReturnsAsync(() => new RenderedPages(2, [new PageRenditions(0, ".jpg", null, null, _ => Task.FromResult<Stream>(new MemoryStream([3])))]));

    await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    RenditionRequest waiting = await Db.RenditionRequests.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((1, (_harness.Time.GetUtcNow() + IngestionRetry.FirstDelay).UtcDateTime, (DateTime?)null), (waiting.Attempts, waiting.NotBefore, waiting.FailedAt));
    Assert.Contains("renderer crashed", waiting.LastError, StringComparison.Ordinal);
    Assert.Null(waiting.LeaseOwner);
    Assert.False(await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    Assert.True(await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken));

    Assert.Contains(RenditionKeys.For(fileId, 0, RenditionKind.Preview), _harness.Storage.Keys);
    Assert.False(await Db.RenditionRequests.AnyAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_KeepsFailing_KeepsFailedAtAfterTheLastAttemptAndIsNotClaimedAgain()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new RenderFailedException("renderer crashed"));

    for (int attempt = 1; attempt <= IngestionRetry.MaxAttempts; attempt++)
    {
      Assert.True(await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken));
      _harness.Time.Advance(IngestionRetry.DelayAfter(attempt));
    }

    RenditionRequest failed = await Db.RenditionRequests.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(IngestionRetry.MaxAttempts, failed.Attempts);
    Assert.NotNull(failed.FailedAt);
    Assert.True(await Requests.HasFailedAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken));
    _harness.Time.Advance(TimeSpan.FromHours(1));
    Assert.False(await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_FileCantBeRendered_FailsAtOnce()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new IngestionRejectedException("The PDF file is damaged and can't be read."));

    await CreateProcessor(splitter.Object).ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    RenditionRequest failed = await Db.RenditionRequests.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(1, failed.Attempts);
    Assert.NotNull(failed.FailedAt);
  }

  [Fact]
  public async Task ProcessNextAsync_SplitterRendersNothingForTheRequestedPage_FailsAtOnce()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 5, RenditionKind.Preview, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    RenditionRequest failed = await Db.RenditionRequests.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.NotNull(failed.FailedAt);
    Assert.Contains("Page 6", failed.LastError, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AddIfMissingAsync_AskedTwice_AddsOneRow()
  {
    Identity fileId = await IngestAsync();

    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);

    Assert.Equal(1, await Db.RenditionRequests.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ClaimAsync_TwoFiles_ClaimsOnlyTheRequestsOfTheFileDueFirst()
  {
    Identity first = await IngestAsync("first.pdf");
    Identity second = await IngestAsync("second.pdf");
    await Requests.AddIfMissingAsync(first, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    await Requests.AddIfMissingAsync(second, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    await Requests.AddIfMissingAsync(first, 1, RenditionKind.Preview, TestContext.Current.CancellationToken);

    IReadOnlyList<RenditionRequest> claimed = await Requests.ClaimAsync(Worker, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

    Assert.Equal([(first, 0), (first, 1)], claimed.Select(r => (r.SourceFileId, r.SourceIndex)));
    Assert.Equal([second], (await Requests.ClaimAsync("other-worker", TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken)).Select(r => r.SourceFileId));
    Assert.Empty(await Requests.ClaimAsync("third-worker", TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CompleteAsync_AnotherWorkersLease_DeletesNothing()
  {
    Identity fileId = await IngestAsync();
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Preview, TestContext.Current.CancellationToken);
    await Requests.ClaimAsync(Worker, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

    Assert.Equal(0, await Requests.CompleteAsync(fileId, "another-worker", TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.RenditionRequests.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_PagePdfOfAPageWithStoredWords_IsRenderedAgainWithTheTextLayer()
  {
    // VIEW-2: page PDFs are a cache; one rendered again must not lose the OCR layer.
    Identity fileId = await IngestAsync();
    using (MemoryStream words = new(OcrWordsJson.Serialize(OcrPages.Of("scanned words"))))
    {
      await _harness.Storage.PutBlobAsync(OcrWordsKeys.For(fileId, 0), words, OcrWordsJson.ContentType, TestContext.Current.CancellationToken);
    }

    string key = RenditionKeys.For(fileId, 0, RenditionKind.Page);
    _harness.Storage.Lose(key);
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Page, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Equal(FakeOcrTextLayerWriter.Layered([2, 0]), await ReadBlobAsync(key));
    Assert.Equal("scanned words", Assert.Single(_harness.LayerWriter.Calls).Page.Text);
  }

  [Fact]
  public async Task ProcessNextAsync_PagePdfOfAPageWithoutWords_IsStoredAsRendered()
  {
    Identity fileId = await IngestAsync();
    string key = RenditionKeys.For(fileId, 1, RenditionKind.Page);
    _harness.Storage.Lose(key);
    await Requests.AddIfMissingAsync(fileId, 1, RenditionKind.Page, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Equal([2, 1], await ReadBlobAsync(key));
    Assert.Empty(_harness.LayerWriter.Calls);
  }

  [Fact]
  public async Task ProcessNextAsync_StoredWordsThatCantBeRead_PagePdfIsStoredWithoutALayer()
  {
    Identity fileId = await IngestAsync();
    using (MemoryStream junk = new([1, 2, 3]))
    {
      await _harness.Storage.PutBlobAsync(OcrWordsKeys.For(fileId, 0), junk, OcrWordsJson.ContentType, TestContext.Current.CancellationToken);
    }

    string key = RenditionKeys.For(fileId, 0, RenditionKind.Page);
    _harness.Storage.Lose(key);
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Page, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Equal([2, 0], await ReadBlobAsync(key));
    Assert.False(await Db.RenditionRequests.AnyAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_ThumbnailOfAPageWithStoredWords_GetsNoLayer()
  {
    Identity fileId = await IngestAsync();
    using (MemoryStream words = new(OcrWordsJson.Serialize(OcrPages.Of("scanned words"))))
    {
      await _harness.Storage.PutBlobAsync(OcrWordsKeys.For(fileId, 0), words, OcrWordsJson.ContentType, TestContext.Current.CancellationToken);
    }

    _harness.Storage.Lose(RenditionKeys.For(fileId, 0, RenditionKind.Thumbnail));
    await Requests.AddIfMissingAsync(fileId, 0, RenditionKind.Thumbnail, TestContext.Current.CancellationToken);

    await CreateProcessor().ProcessNextAsync(Worker, TestContext.Current.CancellationToken);

    Assert.Empty(_harness.LayerWriter.Calls);
  }

  private async Task<byte[]?> ReadBlobAsync(string key)
  {
    StoredBlob? blob = await _harness.Storage.OpenBlobAsync(key, TestContext.Current.CancellationToken);
    if (blob is null)
    {
      return null;
    }

    using (Stream content = blob.Content)
    using (MemoryStream copy = new())
    {
      await content.CopyToAsync(copy, TestContext.Current.CancellationToken);
      return copy.ToArray();
    }
  }

  public void Dispose() => _harness.Dispose();

  private async Task<Identity> IngestAsync(string fileName = "synthetic.pdf")
  {
    await _harness.IngestAsync(fileName);
    return (await Db.SourceFiles.AsNoTracking().SingleAsync(f => f.FileName == fileName, TestContext.Current.CancellationToken)).Id;
  }

  private RenditionRequestProcessor CreateProcessor(IDocumentSplitter? splitter = null)
  {
    Db.ChangeTracker.Clear();
    return new RenditionRequestProcessor(
      Requests,
      new SourceFileRepository(Db),
      _harness.Storage,
      splitter ?? _harness.Splitter,
      _harness.LayerWriter,
      _harness.Time,
      Options.Create(new ProcessingOptions()),
      NullLogger<RenditionRequestProcessor>.Instance);
  }
}