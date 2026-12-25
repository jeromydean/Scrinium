using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Language;
using Polly.Timeout;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Ingestion.Tests;

// The processing worker's side of ingestion (ARCH-3): uploads accepted by DocumentIngestionService are
// claimed and run through Split, Extract and Attach over SQLite, with the fake splitter, the mock metadata
// extractor and the fake page-text extractor.
public sealed class IngestionPipelineTests : IDisposable
{
  private static readonly Identity Uploader = IngestionHarness.Uploader;
  private static readonly DateTimeOffset Now = IngestionHarness.Start;

  // More letters and digits than OcrOptions.DefaultMinTextLayerChars, so the page is not read by OCR.
  private const string LongText = "A text layer with enough letters and digits 2026";

  private readonly IngestionHarness _harness = new();

  private ScriniumDbContext Db => _harness.Db;

  [Fact]
  public async Task ProcessNextAsync_NoJob_ReturnsFalse()
  {
    bool claimed = await _harness.CreatePipeline().ProcessNextAsync(IngestionHarness.Worker, TestContext.Current.CancellationToken);

    Assert.False(claimed);
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_RunsEveryStageInOneClaimAndFinishesTheJob()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");

    int claims = await _harness.ProcessAllAsync();

    Assert.Equal(1, claims);
    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((accepted.JobId, IngestionStage.Done, 0), (job.Id, job.Stage, job.Attempts));
    Assert.Null(job.LockedBy);
    Assert.Null(job.LockedUntil);
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_EveryPageBecomesASheetAtSparsePositionsWithTheUploadFacts()
  {
    _harness.Time.Advance(TimeSpan.FromMinutes(1));
    DateTimeOffset uploadedAt = _harness.Time.GetUtcNow();
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");
    _harness.Time.Advance(TimeSpan.FromMinutes(5));

    await _harness.ProcessAllAsync();

    List<Sheet> sheets = await Db.Sheets.OrderBy(s => s.Position).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([SheetPositions.First, SheetPositions.First + SheetPositions.Step], sheets.Select(s => s.Position));
    Assert.Equal([0, 1], sheets.Select(s => s.SourceIndex));
    Assert.All(sheets, s => Assert.Equal((accepted.BundleId, uploadedAt, Uploader), (s.BundleId, s.UploadedAt, s.UploadedBy)));
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_WritesOneSheetEventPerSheetAtTheUploadTimeByTheSystem()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("test.pdf");
    _harness.Time.Advance(TimeSpan.FromMinutes(5));

    await _harness.ProcessAllAsync();

    List<OutboxMessage> messages = await Db.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    List<Identity> sheetIds = await Db.Sheets.Select(s => s.Id).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Single(messages, m => m.Type == OutboxMessageTypes.BundleIndexed);
    List<OutboxMessage> sheetEvents = messages.Where(m => m.Type == OutboxMessageTypes.SheetIndexed).ToList();
    Assert.Equal(sheetIds.Select(id => OutboxPayload.ForSheet(id, accepted.BundleId)).Order(), sheetEvents.Select(m => m.Payload).Order());
    Assert.All(sheetEvents, m => Assert.Equal(Now.UtcDateTime, m.CreatedAt));
    // Queued at the upload's instant, but attached later by the processing worker as its own system actor.
    Assert.All(sheetEvents, m => TestActors.AssertRecorded(TestActors.System, Now.AddMinutes(5), m));
  }

  [Fact]
  public async Task ProcessNextAsync_FileNameWithQuotes_ProducesValidPayloads()
  {
    await _harness.IngestAsync("evil\"name\\\".pdf");

    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(messages, m => Assert.True(m.Type == OutboxMessageTypes.BundleIndexed
      ? OutboxPayload.TryReadEntityId(m.Payload, out _)
      : OutboxPayload.TryReadSheet(m.Payload, out _)));
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_MarksTheFileReadyWithItsPageCount()
  {
    await _harness.IngestAsync("test.pdf");

    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((SourceFileStatus.Ready, (int?)FakeDocumentSplitter.PageCount), (file.Status, file.PageCount));
    Assert.All(await Db.Sheets.ToListAsync(TestContext.Current.CancellationToken), s => Assert.Equal(file.Id, s.SourceFileId));
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_PreRendersThumbnailAndPageButNoPreviewUnderTheRenditionKeys()
  {
    await _harness.IngestAsync("test.pdf");

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    // The upload itself, then its renditions.
    List<(string Key, string ContentType)> expected = [(SourceFileKeys.For(sourceFileId), ContentTypes.Pdf)];
    for (int sourceIndex = 0; sourceIndex < FakeDocumentSplitter.PageCount; sourceIndex++)
    {
      // The viewing copy is a single-page PDF; the thumbnail is a JPEG. Previews wait until asked for (D18).
      expected.Add((RenditionKeys.For(sourceFileId, sourceIndex, RenditionKind.Page), ContentTypes.Pdf));
      expected.Add((RenditionKeys.For(sourceFileId, sourceIndex, RenditionKind.Thumbnail), ContentTypes.Jpeg));
    }

    Assert.Equal(expected.Order(), _harness.Storage.Puts.Order());
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_AsksTheSplitterForEveryPagesThumbnailAndPage()
  {
    await _harness.IngestAsync("test.pdf");

    RenderRequest request = Assert.Single(_harness.Splitter.Requests);
    Assert.Equal(RenderRequest.AtUpload, request);
    Assert.Null(request.SourceIndexes);
    Assert.Equal([RenditionKind.Page, RenditionKind.Thumbnail], request.Kinds.OrderBy(k => k.ToString()));
  }

  [Fact]
  public async Task ProcessNextAsync_SplitterReturnsAPreviewAnyway_StoresNoPreview()
  {
    RenderedPages rendered = Rendered(CreatePage(0) with { OpenPreviewAsync = _ => Task.FromResult<Stream>(new MemoryStream([3])) });
    await _harness.UploadAsync("preview.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(SplitterReturning(rendered).Object));

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.DoesNotContain(_harness.Storage.Puts, p => p.Key == RenditionKeys.For(sourceFileId, 0, RenditionKind.Preview));
    Assert.Contains(_harness.Storage.Puts, p => p.Key == RenditionKeys.For(sourceFileId, 0, RenditionKind.Thumbnail));
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_StoresEachPagesTextFromTheStoredPdf()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 text source");
    await _harness.UploadAsync("test.pdf", content: content);

    await _harness.ProcessAllAsync();

    Assert.Equal(content, Assert.Single(_harness.PageTexts.Calls));
    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(texts, t => Assert.Equal(sourceFileId, t.SourceFileId));
    Assert.Equal(
      [(0, FakePageTextExtractor.TextOf(0, content)), (1, FakePageTextExtractor.TextOf(1, content))],
      texts.Select(t => (t.SourceIndex, t.Text)));
  }

  [Fact]
  public async Task ProcessNextAsync_OneScannedPage_OcrReadsOnlyThatPageAndTheOtherKeepsItsTextLayer()
  {
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning([string.Empty, LongText]);
    await _harness.UploadAsync("scan.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    Assert.Equal([[2, 0]], _harness.Ocr.Calls);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [(0, FakePageOcr.TextOfPage(0), PageTextSource.Ocr), (1, LongText, PageTextSource.TextLayer)],
      texts.Select(t => (t.SourceIndex, t.Text, t.Source)));
  }

  [Fact]
  public async Task ProcessNextAsync_TextPdf_CallsOcrForNoPageAndStoresTheTextLayer()
  {
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning([LongText, LongText + " too"]);
    await _harness.UploadAsync("text.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    Assert.Empty(_harness.Ocr.Calls);
    Assert.DoesNotContain(_harness.Storage.Opens, key => key.EndsWith("/page", StringComparison.Ordinal));
    List<PageText> texts = await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(2, texts.Count);
    Assert.All(texts, t => Assert.Equal(PageTextSource.TextLayer, t.Source));
  }

  [Fact]
  public async Task ProcessNextAsync_SparseTextLayer_OcrTextWinsWhenItHasMore()
  {
    // A scan with only a page number in its text layer.
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning(["Page 1", LongText]);
    await _harness.UploadAsync("stamped.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    PageText first = await Db.PageTexts.SingleAsync(t => t.SourceIndex == 0, TestContext.Current.CancellationToken);
    Assert.Equal((FakePageOcr.TextOfPage(0), PageTextSource.Ocr), (first.Text, first.Source));
  }

  [Fact]
  public async Task ProcessNextAsync_SparseTextLayerAndWorseOcr_KeepsTheTextLayer()
  {
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning(["Total 42 EUR", LongText]);
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(OcrPages.Of("T0ta1"));
    await _harness.UploadAsync("sparse.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object, ocr: ocr.Object));

    PageText first = await Db.PageTexts.SingleAsync(t => t.SourceIndex == 0, TestContext.Current.CancellationToken);
    Assert.Equal(("Total 42 EUR", PageTextSource.TextLayer), (first.Text, first.Source));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_OcrCannotReadAPage_StoresAnEmptyOcrTextAndTheUploadSucceeds()
  {
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync((OcrPage?)null);
    await _harness.UploadAsync("damaged.png", contentType: ContentTypes.Png);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Done, 0), (job.Stage, job.Attempts));
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([(0, string.Empty, PageTextSource.Ocr), (1, string.Empty, PageTextSource.Ocr)], texts.Select(t => (t.SourceIndex, t.Text, t.Source)));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrRefusesAPage_StoresAnEmptyOcrTextForThatPageOnly()
  {
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ExtractionFailedException("Tika answered 415."))
      .ReturnsAsync(OcrPages.Of("Second page words"));
    await _harness.UploadAsync("odd.png", contentType: ContentTypes.Png);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([string.Empty, "Second page words"], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrDown_RetriesTheStageWithTheFileStillPending()
  {
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Tika answered 503."))
      .ReturnsAsync(OcrPages.Of("page one"))
      .ReturnsAsync(OcrPages.Of("page two"));
    IngestionPipeline pipeline = _harness.CreatePipeline(ocr: ocr.Object);
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (job.Stage, job.Attempts));
    Assert.Contains("Tika answered 503.", job.LastError, StringComparison.Ordinal);
    Assert.Equal(SourceFileStatus.Pending, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal(SourceFileStatus.Ready, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(["page one", "page two"], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrTimesOut_RetriesTheStage()
  {
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutRejectedException("Tika took too long."));
    await _harness.UploadAsync("slow.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (job.Stage, job.Attempts));
  }

  [Fact]
  public async Task ProcessNextAsync_LongScan_CommitsABatchAndARestartReadsOnlyTheRemainingPages()
  {
    // Each page takes 2 minutes; a batch lasts 3: the first page is committed on its own.
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        throw new HttpRequestException("Tika answered 503.");
      }

      _harness.Time.Advance(TimeSpan.FromMinutes(2));
    };
    IngestionPipeline pipeline = _harness.CreatePipeline(ocrOptions: new OcrOptions { BatchDuration = TimeSpan.FromMinutes(1) });
    await _harness.UploadAsync("long-scan.tif", contentType: ContentTypes.Tiff);

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob failed = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (failed.Stage, failed.Attempts));
    PageText committed = await Db.PageTexts.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((0, FakePageOcr.TextOfPage(0), PageTextSource.Ocr), (committed.SourceIndex, committed.Text, committed.Source));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    // Page 0 once, page 1 twice (the failed call and the retry).
    Assert.Equal([[2, 0], [2, 1], [2, 1]], _harness.Ocr.Calls);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([FakePageOcr.TextOfPage(0), FakePageOcr.TextOfPage(1)], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_LongScan_ABatchRenewsTheLease()
  {
    DateTime? lockedUntilDuringSecondPage = null;
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        lockedUntilDuringSecondPage = Db.IngestionJobs.AsNoTracking().Single().LockedUntil;
      }

      _harness.Time.Advance(TimeSpan.FromMinutes(4));
    };
    await _harness.UploadAsync("long-scan.tif", contentType: ContentTypes.Tiff);

    await _harness.ProcessAllAsync();

    // The lease is 10 minutes and the default batch a third of it: page 1 (4 min) is committed, renewing the lease.
    Assert.Equal(IngestionHarness.Start.UtcDateTime + TimeSpan.FromMinutes(4) + new ProcessingOptions().LeaseDuration, lockedUntilDuringSecondPage);
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_PagePdfMissingFromStorage_RendersItAgainAndReadsIt()
  {
    Mock<IPageTextExtractor> pageTexts = new();
    pageTexts
      .Setup(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .Callback(() => _harness.Storage.Lose(RenditionKeys.For(Db.SourceFiles.AsNoTracking().Single().Id, 0, RenditionKind.Page)))
      .ReturnsAsync([string.Empty, LongText]);
    await _harness.UploadAsync("scan.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    Assert.Equal(new RenderRequest([0], [RenditionKind.Page]), _harness.Splitter.Requests[^1]);
    Assert.Equal([[2, 0]], _harness.Ocr.Calls);
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Contains(RenditionKeys.For(fileId, 0, RenditionKind.Page), _harness.Storage.Keys);
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Theory]
  [InlineData(ContentTypes.Jpeg)]
  [InlineData(ContentTypes.Png)]
  [InlineData(ContentTypes.Tiff)]
  public async Task ProcessNextAsync_ImageUpload_DoesNotAskTheExtractorAndStoresEachPagesOcrText(string contentType)
  {
    await _harness.UploadAsync("photo", contentType: contentType);

    await _harness.ProcessAllAsync();

    Assert.Empty(_harness.PageTexts.Calls);
    Assert.Equal(0, await Db.PageTexts.CountAsync(t => t.Source == PageTextSource.TextLayer, TestContext.Current.CancellationToken));
    Assert.Equal([[2, 0], [2, 1]], _harness.Ocr.Calls);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [(0, FakePageOcr.TextOfPage(0), PageTextSource.Ocr), (1, FakePageOcr.TextOfPage(1), PageTextSource.Ocr)],
      texts.Select(t => (t.SourceIndex, t.Text, t.Source)));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Theory]
  [InlineData(FakeDocumentSplitter.PageCount - 1)]
  [InlineData(FakeDocumentSplitter.PageCount + 1)]
  public async Task ProcessNextAsync_PageTextCountDiffersFromThePageCount_StoresNoTextLayerAndOcrReadsEveryPage(int textCount)
  {
    _harness.PageTexts.PageCount = textCount;
    await _harness.UploadAsync("mismatch.pdf");

    await _harness.ProcessAllAsync();

    Assert.Equal(0, await Db.PageTexts.CountAsync(t => t.Source == PageTextSource.TextLayer, TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, _harness.Ocr.Calls.Count);
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.PageTexts.CountAsync(t => t.Source == PageTextSource.Ocr, TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_PageTextExtractorCannotReadTheFile_StoresTheMetadataButNoTextLayer()
  {
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning(null);
    await _harness.UploadAsync("locked.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal(0, await Db.PageTexts.CountAsync(t => t.Source == PageTextSource.TextLayer, TestContext.Current.CancellationToken));
    Assert.NotEqual(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_PageTextExtractorRefusesTheFile_JobCompletesWithoutATextLayer()
  {
    Mock<IPageTextExtractor> pageTexts = new();
    pageTexts
      .Setup(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ExtractionFailedException("Tika answered 415."));
    await _harness.UploadAsync("refused.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Done, 0), (job.Stage, job.Attempts));
    Assert.Equal(0, await Db.PageTexts.CountAsync(t => t.Source == PageTextSource.TextLayer, TestContext.Current.CancellationToken));
    Assert.NotEqual(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_PageTextExtractorDown_RetriesTheStageAndThenStoresOneSetOfTexts()
  {
    Mock<IPageTextExtractor> pageTexts = new();
    pageTexts
      .SetupSequence(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Tika answered 503."))
      .ReturnsAsync(["one", "two"]);
    // Threshold 0: OCR reads no page, so only the Extract stage's texts are stored.
    IngestionPipeline pipeline = _harness.CreatePipeline(pageTextExtractor: pageTexts.Object, ocrOptions: new OcrOptions { MinTextLayerChars = 0 });
    await _harness.UploadAsync("flaky.pdf");

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Extract, 1), (job.Stage, job.Attempts));
    Assert.Contains("Tika answered 503.", job.LastError, StringComparison.Ordinal);
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(["one", "two"], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_PageTextExtractorTimesOut_RetriesTheStage()
  {
    Mock<IPageTextExtractor> pageTexts = new();
    pageTexts
      .Setup(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new TimeoutRejectedException("Tika took too long."));
    await _harness.UploadAsync("slow.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Extract, 1), (job.Stage, job.Attempts));
  }

  [Fact]
  public async Task ProcessNextAsync_MetadataExtractorDown_RetriesTheStage()
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Tika answered 500."));
    await _harness.UploadAsync("down.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(extractor: extractor.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Extract, 1), (job.Stage, job.Attempts));
    Assert.Contains("Tika answered 500.", job.LastError, StringComparison.Ordinal);
    Assert.Equal(SourceFileStatus.Pending, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
  }

  [Fact]
  public async Task ProcessNextAsync_SplitterGetsTheStoredFile()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 split source");
    byte[]? seen = null;
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), "source.pdf", It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .Callback((Stream stream, string _, RenderRequest _, CancellationToken _) => seen = ReadAll(stream))
      .ReturnsAsync(() => Rendered(CreatePage(0)));
    await _harness.UploadAsync("source.pdf", content: content);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));

    Assert.Equal(content, seen);
  }

  [Fact]
  public async Task ProcessNextAsync_NewUpload_StoresTheExtractedMetadataInOrder()
  {
    await _harness.IngestAsync("Invoice 7.pdf");

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    List<SourceFileMetadata> rows = await Db.SourceFileMetadata.OrderBy(m => m.Ordinal).ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(rows, m => Assert.Equal(sourceFileId, m.SourceFileId));
    Assert.Equal(
      [
        (0, "title", "Invoice 7"),
        (1, "author", MockFileMetadataExtractor.Author),
        (2, "keyword", "synthetic"),
        (3, "keyword", "scrinium"),
        (4, "created", MockFileMetadataExtractor.Created),
        (5, "creator_app", MockFileMetadataExtractor.CreatorApp),
        (6, "synthetic", "true"),
      ],
      rows.Select(m => (m.Ordinal, m.Key, m.Value)));
  }

  [Fact]
  public async Task ProcessNextAsync_ExtractorOutput_IsFilteredByThePolicyBeforeStoring()
  {
    Mock<IFileMetadataExtractor> extractor = ExtractorReturning(
    [
      new MetadataEntry("GPSLatitude", "52.37"),
      new MetadataEntry("Title", "  Report  "),
      new MetadataEntry("location", "Somewhere"),
      new MetadataEntry("subject", " "),
      new MetadataEntry("Page Size", "A4"),
    ]);
    await _harness.UploadAsync("report.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(extractor: extractor.Object));

    List<SourceFileMetadata> rows = await Db.SourceFileMetadata.OrderBy(m => m.Ordinal).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([(0, "title", "Report"), (1, "page_size", "A4")], rows.Select(m => (m.Ordinal, m.Key, m.Value)));
  }

  [Fact]
  public async Task ProcessNextAsync_ExtractorGetsTheWholeFileAndItsFacts()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 metadata source");
    byte[]? seen = null;
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), "facts.pdf", ContentTypes.Pdf, It.IsAny<CancellationToken>()))
      .Callback((Stream stream, string _, string _, CancellationToken _) => seen = ReadAll(stream))
      .ReturnsAsync([]);
    await _harness.UploadAsync("facts.pdf", content: content);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(extractor: extractor.Object));

    Assert.Equal(content, seen);
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_ExtractorThrows_JobCompletesWithoutMetadata()
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidDataException("corrupt metadata"));
    IngestionAccepted accepted = await _harness.UploadAsync("broken.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(extractor: extractor.Object));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.True(await Db.Sheets.AnyAsync(s => s.BundleId == accepted.BundleId, TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_SameFileTwice_ProcessesItOnceAndAttachesSheetsToBothBundles()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same content");
    Mock<IFileMetadataExtractor> extractor = ExtractorReturning([new MetadataEntry("title", "first")]);
    IngestionAccepted first = await _harness.UploadAsync("a.pdf", content: content);
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    IngestionAccepted second = await _harness.UploadAsync("b.pdf", tokens: ["user_bob"], content: content);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(extractor: extractor.Object));

    // The call itself is the behavior: a reused file is never read for metadata or page texts again.
    extractor.Verify(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Single(_harness.PageTexts.Calls);
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(s => s.BundleId == first.BundleId, TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(s => s.BundleId == second.BundleId, TestContext.Current.CancellationToken));
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.All(await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken), t => Assert.Equal(fileId, t.SourceFileId));
  }

  [Fact]
  public async Task ProcessNextAsync_Append_ContinuesAfterTheBundlesLastPositionAndRecordsTheChange()
  {
    Identity bundleId = await _harness.IngestAsync("first.pdf");
    _harness.Time.Advance(TimeSpan.FromHours(2));

    await _harness.IngestAsync("second.pdf", bundleId, ["role_other", "user_alice"], uploadedBy: TestPrincipals.Bob);

    Identity secondFileId = (await Db.SourceFiles.SingleAsync(f => f.FileName == "second.pdf", TestContext.Current.CancellationToken)).Id;
    List<Sheet> appended = await Db.Sheets.Where(s => s.SourceFileId == secondFileId).OrderBy(s => s.Position).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([3 * SheetPositions.Step, 4 * SheetPositions.Step], appended.Select(s => s.Position));
    Assert.All(appended, s => Assert.Equal((bundleId, Now.AddHours(2), TestPrincipals.Bob), (s.BundleId, s.UploadedAt, s.UploadedBy)));
    Bundle bundle = await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((10423L, Now, Now.AddHours(2)), (bundle.DocumentNumber, bundle.CreatedAt, bundle.UpdatedAt));

    // One event from the first upload's new bundle, one from the append: the bundle's page count changed (UI-30).
    List<OutboxMessage> bundleEvents = await Db.OutboxMessages.Where(m => m.Type == OutboxMessageTypes.BundleIndexed).OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([OutboxPayload.ForEntity(bundleId), OutboxPayload.ForEntity(bundleId)], bundleEvents.Select(m => m.Payload));
    Assert.Equal(Now.AddHours(2).UtcDateTime, bundleEvents[1].CreatedAt);
  }

  [Fact]
  public async Task ProcessNextAsync_FirstAttach_WritesNoBundleEventOfItsOwn()
  {
    await _harness.IngestAsync("first.pdf");

    // The upload's own BundleIndexed only; the attach to an empty bundle adds sheet events, no bundle event.
    Assert.Single(await Db.OutboxMessages.Where(m => m.Type == OutboxMessageTypes.BundleIndexed).ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_FirstAttach_MakesTheFirstSheetTheAnchorAndAnAppendKeepsIt()
  {
    Identity bundleId = await _harness.IngestAsync("first.pdf");
    Sheet first = await Db.Sheets.OrderBy(s => s.Position).FirstAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    Assert.Equal(first.Id, (await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken)).AnchorSheetId);

    _harness.Time.Advance(TimeSpan.FromHours(1));
    await _harness.IngestAsync("second.pdf", bundleId, ["role_other", "user_alice"], uploadedBy: TestPrincipals.Bob);

    Db.ChangeTracker.Clear();
    Assert.Equal(first.Id, (await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken)).AnchorSheetId);
  }

  [Fact]
  public async Task SplitStage_Run_RecordsThePageCountButWritesNoPageTexts()
  {
    await _harness.UploadAsync("split.pdf");
    IngestionJob job = await ClaimAsync();
    SplitStage split = new(Db, _harness.Storage, new SourceFileRepository(Db), _harness.Jobs, _harness.Splitter, UploadGate(), Options.Create(new ProcessingOptions()));

    Assert.Equal(StageOutcome.Advanced, await split.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Equal((int?)FakeDocumentSplitter.PageCount, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).PageCount);
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SplitStage_RunTwice_AdvancesBothTimes()
  {
    await _harness.UploadAsync("twice.pdf");
    IngestionJob job = await ClaimAsync();
    SplitStage split = new(Db, _harness.Storage, new SourceFileRepository(Db), _harness.Jobs, _harness.Splitter, UploadGate(), Options.Create(new ProcessingOptions()));

    Assert.Equal(StageOutcome.Advanced, await split.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));
    Db.ChangeTracker.Clear();
    Assert.Equal(StageOutcome.Advanced, await split.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Equal((int?)FakeDocumentSplitter.PageCount, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).PageCount);
  }

  [Fact]
  public async Task SplitStage_AnotherWorkerTookTheJob_CommitsNothing()
  {
    await _harness.UploadAsync("taken.pdf");
    IngestionJob job = await ClaimAsync();
    SplitStage split = new(Db, _harness.Storage, new SourceFileRepository(Db), _harness.Jobs, _harness.Splitter, UploadGate(), Options.Create(new ProcessingOptions()));

    StageOutcome outcome = await split.RunAsync(job, "another-worker", TestContext.Current.CancellationToken);

    Assert.Equal(StageOutcome.LeaseLost, outcome);
    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.Null((await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).PageCount);
  }

  [Fact]
  public async Task ProcessNextAsync_TransientSplitterError_RetriesAfterTheBackoff()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .SetupSequence(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("renderer down"))
      .ReturnsAsync(() => Rendered(CreatePage(0)));
    IngestionPipeline pipeline = _harness.CreatePipeline(splitter.Object);
    await _harness.UploadAsync("flaky.pdf");

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Split, 1, (Now + IngestionRetry.FirstDelay).UtcDateTime), (job.Stage, job.Attempts, job.NotBefore));
    Assert.Contains("renderer down", job.LastError, StringComparison.Ordinal);
    Assert.Null(job.LockedBy);
    Assert.Equal(0, await _harness.ProcessAllAsync(pipeline));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal(1, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    Assert.Contains(_harness.PipelineLogger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("attempt 1", StringComparison.Ordinal));
  }

  [Fact]
  public async Task ProcessNextAsync_SplitterKeepsFailing_FailsAfterMaxAttemptsAndLogsAnError()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("renderer down"));
    IngestionPipeline pipeline = _harness.CreatePipeline(splitter.Object);
    await _harness.UploadAsync("broken.pdf");

    for (int attempt = 1; attempt <= IngestionRetry.MaxAttempts; attempt++)
    {
      Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));
      if (attempt < IngestionRetry.MaxAttempts)
      {
        _harness.Time.Advance(IngestionRetry.DelayAfter(attempt));
      }
    }

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, IngestionRetry.MaxAttempts), (job.Stage, job.Attempts));
    Assert.Null(job.RejectionReason);
    Assert.Equal(SourceFileStatus.Failed, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
    LogEntry error = Assert.Single(_harness.PipelineLogger.Entries, e => e.Level == LogLevel.Error);
    Assert.Contains("renderer down", error.Message, StringComparison.Ordinal);
    _harness.Time.Advance(TimeSpan.FromHours(1));
    Assert.Equal(0, await _harness.ProcessAllAsync(pipeline));
  }

  [Fact]
  public async Task ProcessNextAsync_NoPages_FailsAtOnceWithTheReasonAndFailsTheFile()
  {
    await _harness.UploadAsync("empty.pdf");

    Assert.Equal(1, await _harness.ProcessAllAsync(_harness.CreatePipeline(SplitterReturning(Rendered()).Object)));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, SplitStage.NoPagesMessage), (job.Stage, job.RejectionReason));
    Assert.Equal(SourceFileStatus.Failed, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
  }

  [Fact]
  public async Task ProcessNextAsync_SplitterRejectsTheFile_FailsAtOnceWithItsReasonWithoutRetrying()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new IngestionRejectedException("The PDF is password-protected."));
    await _harness.UploadAsync("locked.pdf");

    Assert.Equal(1, await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object)));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, "The PDF is password-protected.", 1), (job.Stage, job.RejectionReason, job.Attempts));
    Assert.Equal(SourceFileStatus.Failed, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
    _harness.Time.Advance(TimeSpan.FromHours(1));
    Assert.Equal(0, await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object)));
  }

  [Fact]
  public async Task ProcessNextAsync_BlobMissing_FailsAtOnce()
  {
    await _harness.UploadAsync("lost.pdf");
    SourceFile file = await Db.SourceFiles.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    _harness.Storage.Lose(SourceFileKeys.For(file.Id));

    await _harness.ProcessAllAsync();

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, "The uploaded file is missing from storage."), (job.Stage, job.RejectionReason));
  }

  [Fact]
  public async Task ProcessNextAsync_FailedNewUpload_KeepsItsEmptyBundleAndItsAccess()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("empty.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(SplitterReturning(Rendered()).Object));

    // API-2: kept (empty, so invisible) so the uploader can retry with the same number and access.
    Bundle bundle = await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((accepted.BundleId, accepted.DocumentNumber), (bundle.Id, bundle.DocumentNumber));
    Assert.NotEqual(0, await Db.Acls.CountAsync(a => a.ResourceId == accepted.BundleId, TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    List<string> bundleEvents = await Db.OutboxMessages.Where(m => m.Type == OutboxMessageTypes.BundleIndexed).Select(m => m.Payload).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([OutboxPayload.ForEntity(accepted.BundleId)], bundleEvents);
    Assert.Equal(IngestionStage.Failed, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_FailedAppend_LeavesTheBundleAndItsSheets()
  {
    Identity bundleId = await _harness.IngestAsync("first.pdf");
    await _harness.UploadAsync("empty.pdf", bundleId);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(SplitterReturning(Rendered()).Object));

    Assert.Equal(bundleId, (await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_FailedUploadWhileAnotherUploadWillFillTheBundle_KeepsTheBundle()
  {
    IngestionAccepted first = await _harness.UploadAsync("empty.pdf");
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    await _harness.UploadAsync("good.pdf", first.BundleId);
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .SetupSequence(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => Rendered())
      .ReturnsAsync(() => Rendered(CreatePage(0)));

    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));

    Assert.Equal(first.BundleId, (await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(1, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_FileStillPendingForAnotherJob_WaitsWithoutCountingAnAttemptThenAttaches()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 shared");
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .SetupSequence(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("renderer down"))
      .ReturnsAsync(() => Rendered(CreatePage(0)));
    IngestionPipeline pipeline = _harness.CreatePipeline(splitter.Object);
    await _harness.UploadAsync("a.pdf", content: content);
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    IngestionAccepted second = await _harness.UploadAsync("b.pdf", content: content);

    // The owner fails once and waits 10 s; the second job finds the file pending and waits 5 s.
    Assert.Equal(2, await _harness.ProcessAllAsync(pipeline));

    IngestionJob waiting = await Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == second.JobId, TestContext.Current.CancellationToken);
    DateTime now = _harness.Time.GetUtcNow().UtcDateTime;
    Assert.Equal((IngestionStage.Attach, 0, now + IngestionRetry.WaitForSourceFile), (waiting.Stage, waiting.Attempts, waiting.NotBefore));
    Assert.Null(waiting.LockedBy);

    // The owner retries and finishes; the waiting job looks again once its wait is over.
    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);
    _harness.Time.Advance(IngestionRetry.WaitForSourceFile);
    await _harness.ProcessAllAsync(pipeline);

    Assert.All(await Db.IngestionJobs.ToListAsync(TestContext.Current.CancellationToken), j => Assert.Equal(IngestionStage.Done, j.Stage));
    Assert.Equal(1, await Db.Sheets.CountAsync(s => s.BundleId == second.BundleId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_FileStillAtOcrForAnotherJob_WaitsAtAttachUntilOcrMarksTheFileReady()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 shared scan");
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Tika answered 503."))
      .ReturnsAsync(OcrPages.Of("page one"))
      .ReturnsAsync(OcrPages.Of("page two"));
    _harness.PageTexts.PageCount = 0;
    IngestionPipeline pipeline = _harness.CreatePipeline(ocr: ocr.Object);
    IngestionAccepted first = await _harness.UploadAsync("a.pdf", content: content);
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    IngestionAccepted second = await _harness.UploadAsync("b.pdf", content: content);

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob owner = await Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == first.JobId, TestContext.Current.CancellationToken);
    IngestionJob waiting = await Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == second.JobId, TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (owner.Stage, owner.Attempts));
    Assert.Equal((IngestionStage.Attach, 0), (waiting.Stage, waiting.Attempts));
    Assert.Equal(SourceFileStatus.Pending, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);
    _harness.Time.Advance(IngestionRetry.WaitForSourceFile);
    await _harness.ProcessAllAsync(pipeline);

    Assert.All(await Db.IngestionJobs.ToListAsync(TestContext.Current.CancellationToken), j => Assert.Equal(IngestionStage.Done, j.Stage));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(s => s.BundleId == second.BundleId, TestContext.Current.CancellationToken));
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(["page one", "page two"], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_FileFailedForAnotherJob_FailsTheWaitingJob()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 shared and empty");
    await _harness.UploadAsync("a.pdf", content: content);
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    IngestionAccepted second = await _harness.UploadAsync("b.pdf", content: content);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(SplitterReturning(Rendered()).Object));

    IngestionJob waiting = await Db.IngestionJobs.AsNoTracking().SingleAsync(j => j.Id == second.JobId, TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, "The file could not be processed."), (waiting.Stage, waiting.RejectionReason));
  }

  [Fact]
  public async Task ProcessNextAsync_TargetBundleDeletedMeanwhile_FailsTheJob()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("orphan.pdf");
    BundleRepository bundles = new(Db);
    Bundle bundle = await bundles.GetByIdAsync(accepted.BundleId, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("No bundle.");
    await bundles.DeleteAsync(bundle, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();

    await _harness.ProcessAllAsync();

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(IngestionStage.Failed, job.Stage);
    Assert.Equal("The document this upload was added to no longer exists.", job.RejectionReason);
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_RenditionPutFails_RetriesTheSplitAndOverwritesTheRenditions()
  {
    // Queued after the upload, whose own PUT must succeed.
    await _harness.UploadAsync("retry.pdf");
    _harness.Storage.PutFailures.Enqueue(new HttpRequestException("storage down"));

    await _harness.ProcessAllAsync();
    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync();

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Contains(RenditionKeys.For(fileId, 1, RenditionKind.Thumbnail), _harness.Storage.Keys);
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  public void Dispose() => _harness.Dispose();

  private async Task<IngestionJob> ClaimAsync() =>
    await _harness.Jobs.ClaimAsync(IngestionHarness.Worker, TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken)
      ?? throw new InvalidOperationException("No job to claim.");

  private static RenditionUploadGate UploadGate() => new(Options.Create(new ProcessingOptions()));

  private static Mock<IDocumentSplitter> SplitterReturning(RenderedPages rendered)
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(rendered);
    return splitter;
  }

  private static RenderedPages Rendered(params PageRenditions[] pages) => new(pages.Length, pages);

  private static Mock<IFileMetadataExtractor> ExtractorReturning(IReadOnlyList<MetadataEntry> entries)
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(entries);
    return extractor;
  }

  [Fact]
  public async Task ProcessNextAsync_ScannedPages_StoreEachPagesWordsAndAPagePdfWithTheTextLayer()
  {
    // VIEW-2: a page whose OCR text wins keeps its word boxes and gets them as an invisible layer in its page PDF.
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync();

    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    for (int page = 0; page < FakeDocumentSplitter.PageCount; page++)
    {
      OcrPage? words = await ReadWordsAsync(fileId, page);
      Assert.NotNull(words);
      Assert.Equal(FakePageOcr.TextOfPage(page), words.Text);
      Assert.Equal(FakeOcrTextLayerWriter.Layered([2, (byte)page]), await ReadBlobAsync(RenditionKeys.For(fileId, page, RenditionKind.Page)));
    }

    Assert.Equal([[2, 0], [2, 1]], _harness.LayerWriter.Calls.Select(c => c.PagePdf));
    Assert.Contains((OcrWordsKeys.For(fileId, 0), OcrWordsJson.ContentType), _harness.Storage.Puts);
  }

  [Fact]
  public async Task ProcessNextAsync_TextLayerWinsOverOcr_StoresNoWordsAndKeepsThePagePdf()
  {
    Mock<IPageTextExtractor> pageTexts = PageTextExtractorReturning(["Total 42 EUR", LongText]);
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(OcrPages.Of("T0ta1"));
    await _harness.UploadAsync("sparse.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(pageTextExtractor: pageTexts.Object, ocr: ocr.Object));

    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Null(await ReadWordsAsync(fileId, 0));
    Assert.Equal([2, 0], await ReadBlobAsync(RenditionKeys.For(fileId, 0, RenditionKind.Page)));
    Assert.Empty(_harness.LayerWriter.Calls);
  }

  [Fact]
  public async Task ProcessNextAsync_OcrCannotReadAPage_StoresNoWordsForIt()
  {
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((OcrPage?)null)
      .ReturnsAsync(OcrPage.Empty);
    await _harness.UploadAsync("blank.png", contentType: ContentTypes.Png);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Null(await ReadWordsAsync(fileId, 0));
    Assert.Null(await ReadWordsAsync(fileId, 1));
    Assert.Empty(_harness.LayerWriter.Calls);
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_TiltedScan_KeepsTheStraightenedReadPlacedOnThePage()
  {
    // ING-10: OCR reads nothing on the page and everything on its straightened copy, which is only a copy for OCR.
    _harness.Straightener.Copy = StraightCopy;
    Mock<IPageOcr> ocr = OcrReading(OcrPage.Empty, OcrPages.Of("Words on the tilted page"));
    await _harness.UploadAsync("tilted.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Assert.Equal([[2, 0], [2, 1]], _harness.Straightener.Calls);
    List<PageText> texts = await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(texts, t => Assert.Equal(("Words on the tilted page", PageTextSource.Ocr), (t.Text, t.Source)));
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    OcrPage? words = await ReadWordsAsync(fileId, 0);
    Assert.NotNull(words);
    Assert.Equal((800, 900, 20.5), (words.Width, words.Height, words.SkewDegrees));
    Assert.Equal(new OcrBox(-80, -30, -30, 0), words.Lines[0].Words[0].Box);
    Assert.Equal([[2, 0], [2, 1]], _harness.LayerWriter.Calls.Select(c => c.PagePdf));
    Assert.Contains(await Db.IngestionJobEvents.ToListAsync(TestContext.Current.CancellationToken), e => e.Detail == "Read 2 pages by OCR, 2 straightened");
  }

  [Fact]
  public async Task ProcessNextAsync_ScanReadWell_IsNotStraightened()
  {
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(OcrPages.Of(WellRead));
    await _harness.UploadAsync("good.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Assert.Empty(_harness.Straightener.Calls);
    Assert.Equal(2, ocr.Invocations.Count);
  }

  [Fact]
  public async Task ProcessNextAsync_StraightenedReadIsWorse_KeepsTheFirstRead()
  {
    _harness.Straightener.Copy = StraightCopy;
    Mock<IPageOcr> ocr = OcrReading(OcrPages.Of("A short but good page"), OcrPages.Of("A sh"));
    await _harness.UploadAsync("short.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Assert.Equal(2, _harness.Straightener.Calls.Count);
    List<PageText> texts = await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(texts, t => Assert.Equal("A short but good page", t.Text));
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Equal(0, (await ReadWordsAsync(fileId, 0))?.SkewDegrees);
  }

  public static TheoryData<Exception> SecondReadErrors => new()
  {
    new ExtractionFailedException("Tika answered 415."),
    new TimeoutRejectedException("Tika took too long."),
    new HttpRequestException("Tika answered 500.", null, HttpStatusCode.InternalServerError),
  };

  [Theory]
  [MemberData(nameof(SecondReadErrors))]
  public async Task ProcessNextAsync_StraightenedCopyFailsInOcr_KeepsTheFirstReadAndTheUploadSucceeds(Exception error)
  {
    _harness.Straightener.Copy = StraightCopy;
    Mock<IPageOcr> ocr = new();
    ocr
      .Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .Returns((Stream page, CancellationToken _) => page.Length == StraightCopy.Pdf.Length ? Task.FromException<OcrPage?>(error) : Task.FromResult<OcrPage?>(OcrPages.Of("Few words")));
    await _harness.UploadAsync("odd.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    Assert.Equal((IngestionStage.Done, 0), await Db.IngestionJobs.Select(j => new ValueTuple<IngestionStage, int>(j.Stage, j.Attempts)).SingleAsync(TestContext.Current.CancellationToken));
    Assert.All(await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken), t => Assert.Equal("Few words", t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrUnreachableForTheStraightenedCopy_RetriesTheStage()
  {
    _harness.Straightener.Copy = StraightCopy;
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(OcrPage.Empty)
      .ThrowsAsync(new HttpRequestException("Connection refused."));
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (job.Stage, job.Attempts));
  }

  // Over 100 letters, so OCR's read needs no second one.
  private const string WellRead =
    "The quarterly maintenance report lists seven pumps and one compressor inspected in March\nand every one of them passed without any remark";

  // 3 bytes, unlike the fake splitter's page PDFs (2 bytes); 200 × 100 pixels larger than the page.
  private static readonly StraightenedPage StraightCopy = new([7, 7, 7], 20.5, 1000, 1000, 800, 900);

  // Reads one thing on the pages and another on the straightened copy.
  private static Mock<IPageOcr> OcrReading(OcrPage page, OcrPage copy)
  {
    Mock<IPageOcr> ocr = new();
    ocr
      .Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Stream input, CancellationToken _) => input.Length == StraightCopy.Pdf.Length ? copy : page);
    return ocr;
  }

  [Fact]
  public async Task ProcessNextAsync_StoreFailsForOnePage_KeepsThePageAlreadyReadAndTheRetryReadsTheOther()
  {
    // Page 0's words and layered page PDF are stored, then storing page 1's words fails: page 0 is committed before the
    // stage fails (ING-12), so the retry reads only page 1.
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        _harness.Storage.PutFailures.Enqueue(new HttpRequestException("The store answered 503."));
      }
    };
    IngestionPipeline pipeline = _harness.CreatePipeline();
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(pipeline);

    IngestionJob failed = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Ocr, 1), (failed.Stage, failed.Attempts));
    Assert.Equal(0, (await Db.PageTexts.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).SourceIndex);

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Equal(FakeOcrTextLayerWriter.Layered([2, 0]), await ReadBlobAsync(RenditionKeys.For(fileId, 0, RenditionKind.Page)));
    Assert.Equal(FakeOcrTextLayerWriter.Layered([2, 1]), await ReadBlobAsync(RenditionKeys.For(fileId, 1, RenditionKind.Page)));
    Assert.NotNull(await ReadWordsAsync(fileId, 1));
    Assert.Equal([[2, 0], [2, 1], [2, 1]], _harness.Ocr.Calls);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task ProcessNextAsync_ExtractorBusy_WaitsWithoutCountingAnAttemptThenStoresTheTexts(bool atMetadata)
  {
    // ISSUE-18: a full Tika must not be taken for a file that can't be read.
    Mock<IFileMetadataExtractor> metadata = new();
    Mock<IPageTextExtractor> pageTexts = new();
    ExtractorBusyException busy = new("Tika was still busy.");
    ISetupSequentialResult<Task<IReadOnlyList<MetadataEntry>>> metadataAnswers = metadata
      .SetupSequence(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()));
    ISetupSequentialResult<Task<IReadOnlyList<string>?>> textAnswers = pageTexts
      .SetupSequence(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()));
    if (atMetadata)
    {
      metadataAnswers.ThrowsAsync(busy);
    }
    else
    {
      metadataAnswers.ReturnsAsync([new MetadataEntry("dc:title", "Synthetic")]);
      textAnswers.ThrowsAsync(busy);
    }

    metadataAnswers.ReturnsAsync([new MetadataEntry("dc:title", "Synthetic")]);
    textAnswers.ReturnsAsync([LongText, LongText]);
    IngestionPipeline pipeline = _harness.CreatePipeline(extractor: metadata.Object, pageTextExtractor: pageTexts.Object);
    await _harness.UploadAsync("busy.pdf");

    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    await AssertWaitsForTheExtractorAsync(IngestionStage.Extract);
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.WaitForExtractor);
    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal([LongText, LongText], await Db.PageTexts.Select(t => t.Text).ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrBusy_KeepsThePagesReadAndReadsTheRestLaterWithoutCountingAnAttempt()
  {
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        throw new ExtractorBusyException("Tika was still busy.");
      }
    };
    IngestionPipeline pipeline = _harness.CreatePipeline();
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);

    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    await AssertWaitsForTheExtractorAsync(IngestionStage.Ocr);
    PageText kept = await Db.PageTexts.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((0, FakePageOcr.TextOfPage(0)), (kept.SourceIndex, kept.Text));

    _harness.Time.Advance(IngestionRetry.WaitForExtractor);
    Assert.Equal(1, await _harness.ProcessAllAsync(pipeline));

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal([[2, 0], [2, 1], [2, 1]], _harness.Ocr.Calls);
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([FakePageOcr.TextOfPage(0), FakePageOcr.TextOfPage(1)], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task ProcessNextAsync_OcrBusyForTheStraightenedCopy_WaitsInsteadOfKeepingThePoorFirstRead()
  {
    _harness.Straightener.Copy = StraightCopy;
    Mock<IPageOcr> ocr = new();
    ocr
      .SetupSequence(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(OcrPages.Of("Poor"))
      .ThrowsAsync(new ExtractorBusyException("Tika was still busy."));
    await _harness.UploadAsync("tilted.jpg", contentType: ContentTypes.Jpeg);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: ocr.Object));

    await AssertWaitsForTheExtractorAsync(IngestionStage.Ocr);
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(IngestionRetry.WaitForExtractor);
    await _harness.ProcessAllAsync(_harness.CreatePipeline(ocr: OcrReading(OcrPages.Of("Poor"), OcrPages.Of("Words on the tilted page")).Object));

    Assert.All(await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken), t => Assert.Equal("Words on the tilted page", t.Text));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_WorkerStopsAfterAPagesLayerWasWritten_TheNextRunWritesItAgainOnce()
  {
    // Page 0's words and layered page PDF are stored, then the worker stops before the batch commits: the next run reads
    // page 0 again (its page PDF now has the layer) and must not add a second layer.
    using (CancellationTokenSource stop = new())
    {
      _harness.Ocr.BeforeEach = call =>
      {
        if (call == 1)
        {
          stop.Cancel();
          stop.Token.ThrowIfCancellationRequested();
        }
      };
      await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);
      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _harness.CreatePipeline().ProcessNextAsync(IngestionHarness.Worker, stop.Token));
    }

    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));

    _harness.Time.Advance(new ProcessingOptions().LeaseDuration + TimeSpan.FromSeconds(1));
    await _harness.ProcessAllAsync();

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.Equal([2, 0, FakeOcrTextLayerWriter.Marker], _harness.Ocr.Calls[2]);
    Assert.Equal(FakeOcrTextLayerWriter.Layered([2, 0]), await ReadBlobAsync(RenditionKeys.For(fileId, 0, RenditionKind.Page)));
  }

  private async Task AssertWaitsForTheExtractorAsync(IngestionStage stage)
  {
    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    DateTime due = _harness.Time.GetUtcNow().UtcDateTime + IngestionRetry.WaitForExtractor;
    Assert.Equal((stage, 0, due), (job.Stage, job.Attempts, job.NotBefore));
    Assert.Null(job.LockedBy);
    Assert.Null(job.LastError);
  }

  [Fact]
  public async Task ProcessNextAsync_PagePdfMissingAtOcrAndWordsStored_RendersItAgainWithTheLayer()
  {
    // The page PDF is a cache: rendered again at the Ocr stage, it gets the layer of words a previous attempt stored.
    await _harness.UploadAsync("scan.jpg", contentType: ContentTypes.Jpeg);
    _harness.Ocr.BeforeEach = call =>
    {
      if (call == 1)
      {
        throw new HttpRequestException("Tika answered 503.");
      }
    };
    IngestionPipeline pipeline = _harness.CreatePipeline(ocrOptions: new OcrOptions { BatchDuration = TimeSpan.Zero });
    await _harness.ProcessAllAsync(pipeline);
    Identity fileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    Assert.NotNull(await ReadWordsAsync(fileId, 0));

    // Page 1 has no words; storing its words for test purposes makes the re-render path show the layer.
    using (MemoryStream words = new(OcrWordsJson.Serialize(OcrPages.Of("stored before"))))
    {
      await _harness.Storage.PutBlobAsync(OcrWordsKeys.For(fileId, 1), words, OcrWordsJson.ContentType, TestContext.Current.CancellationToken);
    }

    _harness.Storage.Lose(RenditionKeys.For(fileId, 1, RenditionKind.Page));
    _harness.Ocr.BeforeEach = null;
    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync(pipeline);

    // Rendered again with the stored words' layer, read by OCR as such, then written with the new words (unchanged).
    Assert.Equal([2, 1, FakeOcrTextLayerWriter.Marker], _harness.Ocr.Calls[^1]);
    Assert.Equal(FakeOcrTextLayerWriter.Layered([2, 1]), await ReadBlobAsync(RenditionKeys.For(fileId, 1, RenditionKind.Page)));
  }

  private async Task<OcrPage?> ReadWordsAsync(Identity fileId, int page)
  {
    byte[]? stored = await ReadBlobAsync(OcrWordsKeys.For(fileId, page));
    return stored is null ? null : OcrWordsJson.Deserialize(stored);
  }

  private async Task<byte[]?> ReadBlobAsync(string key)
  {
    StoredBlob? blob = await _harness.Storage.OpenBlobAsync(key, TestContext.Current.CancellationToken);
    if (blob is null)
    {
      return null;
    }

    using (Stream content = blob.Content)
    {
      return ReadAll(content);
    }
  }

  private static Mock<IPageTextExtractor> PageTextExtractorReturning(IReadOnlyList<string>? texts)
  {
    Mock<IPageTextExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(texts);
    return extractor;
  }

  private static PageRenditions CreatePage(int sourceIndex) =>
    new(
      sourceIndex,
      ".jpg",
      _ => Task.FromResult<Stream>(new MemoryStream([1])),
      _ => Task.FromResult<Stream>(new MemoryStream([2])));

  private static byte[] ReadAll(Stream stream)
  {
    using (MemoryStream copy = new())
    {
      stream.CopyTo(copy);
      return copy.ToArray();
    }
  }
}