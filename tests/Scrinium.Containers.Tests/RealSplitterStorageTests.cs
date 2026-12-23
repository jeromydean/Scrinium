using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Ingestion;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Containers.Tests;

// ING-1: the processing pipeline with the real splitter (the processing worker's executable as the
// render child process) on PostgreSQL, storing real renditions in SeaweedFS.
public sealed class RealSplitterStorageTests
{
  private static readonly string[] Tokens = ["user_test-real", "role_test"];
  private static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly SeaweedFsFixture _seaweedFs;
  private readonly FakeTimeProvider _time = new(Now);

  public RealSplitterStorageTests(PostgresFixture postgres, SeaweedFsFixture seaweedFs)
  {
    _postgres = postgres;
    _seaweedFs = seaweedFs;
  }

  [ContainerFact]
  public async Task ProcessNextAsync_SyntheticPdf_StoresAJpegThumbnailAndAOnePagePdfPerPageAndNoPreview()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    byte[] pdf = SyntheticPdf.CreateDocument([["Real splitter " + Guid.NewGuid().ToString("N")], ["Page two"], ["Page three"]]);

    using (HttpClient client = new() { BaseAddress = await _seaweedFs.FilerUrlAsync(ct) })
    {
      SeaweedFSStorageService storage = new(client);
      Identity bundleId = await UploadAsync(database, storage, pdf, ct);
      await ProcessAllAsync(database, storage, ct);

      await using (ScriniumDbContext context = database.CreateContext())
      {
        Assert.Equal(IngestionStage.Done, (await context.IngestionJobs.AsNoTracking().SingleAsync(j => j.BundleId == bundleId, ct)).Stage);
        List<Sheet> sheets = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).ToListAsync(ct);
        Assert.Equal([0, 1, 2], sheets.Select(s => s.SourceIndex));
        Identity fileId = sheets[0].SourceFileId;
        SourceFile file = await context.SourceFiles.AsNoTracking().SingleAsync(f => f.Id == fileId, ct);
        Assert.Equal((SourceFileStatus.Ready, (int?)3), (file.Status, file.PageCount));

        for (int index = 0; index < 3; index++)
        {
          StoredBlob thumbnail = await storage.OpenBlobAsync(RenditionKeys.For(fileId, index, RenditionKind.Thumbnail), ct) ?? throw new InvalidOperationException("No thumbnail.");
          await using (thumbnail.Content)
          {
            Assert.Equal(ContentTypes.Jpeg, thumbnail.ContentType);
            Assert.Equal([0xFF, 0xD8], (await ReadAllAsync(thumbnail.Content, ct))[..2]);
          }

          StoredBlob page = await storage.OpenBlobAsync(RenditionKeys.For(fileId, index, RenditionKind.Page), ct) ?? throw new InvalidOperationException("No page.");
          await using (page.Content)
          {
            Assert.Equal(ContentTypes.Pdf, page.ContentType);
            using (PdfPageRenderer onePage = PdfPageRenderer.Open(await ReadAllAsync(page.Content, ct)))
            {
              Assert.Equal(1, onePage.PageCount);
            }
          }

          Assert.False(await storage.BlobExistsAsync(RenditionKeys.For(fileId, index, RenditionKind.Preview), ct));
        }
      }
    }
  }

  private async Task<Identity> UploadAsync(PostgresTestDatabase database, IStorageService storage, byte[] pdf, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    using (MemoryStream file = new(pdf))
    {
      UuidV7IdGenerator ids = new(_time);
      DocumentIngestionService service = new(
        context,
        storage,
        new BundleRepository(context),
        new SourceFileRepository(context),
        new OutboxRepository(context, ids, _time),
        new AclRepository(context, ids),
        new IngestionJobRepository(context, _time),
        new PostgresDocumentNumberAllocator(context),
        new TagRepository(context, ids, TestActors.PersonOrigin, _time),
        new AccessTagRepository(context, ids, TestActors.PersonOrigin, _time),
        new DocumentTypeRepository(context, ids, TestActors.PersonOrigin, _time),
        ids,
        TestActors.PersonOrigin,
        _time,
        NullLogger<DocumentIngestionService>.Instance);
      return (await service.IngestDocumentAsync(file, "Synthetic real pages.pdf", ContentTypes.Pdf, null, new Uploader(TestPrincipals.Alice, Tokens, AccessEntry.ForTokens(Tokens, AccessLevel.Manage, AclSource.UploadDefault)), ct)).BundleId;
    }
  }

  private async Task ProcessAllAsync(PostgresTestDatabase database, IStorageService storage, CancellationToken ct)
  {
    while (true)
    {
      await using (ScriniumDbContext context = database.CreateContext())
      {
        if (!await CreatePipeline(context, storage).ProcessNextAsync("worker", ct))
        {
          return;
        }
      }
    }
  }

  private IngestionPipeline CreatePipeline(ScriniumDbContext context, IStorageService storage)
  {
    UuidV7IdGenerator ids = new(_time);
    IOptions<ProcessingOptions> options = Options.Create(new ProcessingOptions());
    SourceFileRepository sourceFiles = new(context);
    BundleRepository bundles = new(context);
    SheetRepository sheets = new(context);
    OutboxRepository outbox = new(context, ids, _time);
    IngestionJobRepository jobs = new(context, _time);
    RenderCommandLine commandLine = new(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Scrinium.Processing.exe" : "Scrinium.Processing"), []);
    OutOfProcessDocumentSplitter splitter = new(
      new ProcessRenderRunner(commandLine),
      Options.Create(new RenderProcessOptions()),
      _time,
      NullLogger<OutOfProcessDocumentSplitter>.Instance);
    return new IngestionPipeline(
      context,
      jobs,
      sourceFiles,
      // Only PDF and images are uploaded here: nothing reaches the converter.
      new ConvertStage(context, storage, sourceFiles, jobs, new PassThroughConversionInputPreparer(), new Mock<IDocumentConverter>(MockBehavior.Strict).Object, ids, options, NullLogger<ConvertStage>.Instance),
      new SplitStage(context, storage, sourceFiles, jobs, splitter, options),
      // Page texts come from Tika, which TikaExtractionTests covers; here they are left out.
      new ExtractStage(context, storage, sourceFiles, jobs, new MockFileMetadataExtractor(), NoPageTexts(), options, NullLogger<ExtractStage>.Instance),
      // OCR comes from Tika, which TikaOcrTests covers; here it reads nothing.
      new OcrStage(context, storage, sourceFiles, jobs, NoOcrText(), splitter, new OcrTextLayerWriter(), _time, options, NullLogger<OcrStage>.Instance),
      new AttachStage(context, sourceFiles, bundles, sheets, outbox, jobs, ids, new FixedRequestOrigin(TestActors.System), _time, options),
      _time,
      options,
      NullLogger<IngestionPipeline>.Instance);
  }

  private static IPageTextExtractor NoPageTexts()
  {
    Mock<IPageTextExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractPageTextsAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyList<string>?)null);
    return extractor.Object;
  }

  private static IPageOcr NoOcrText()
  {
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(OcrPage.Empty);
    return ocr.Object;
  }

  private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
  {
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, ct);
      return copy.ToArray();
    }
  }
}