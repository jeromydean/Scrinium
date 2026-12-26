using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Ingestion.Conversion;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// The upload service and the processing pipeline over one in-memory SQLite database, with in-memory
/// storage, sequential ids, counting document numbers and fake time.
/// </summary>
public sealed class IngestionHarness : IDisposable
{
  /// <summary>The worker id the pipeline claims jobs as.</summary>
  public const string Worker = "test-worker";

  /// <summary>The default uploader.</summary>
  public static readonly Identity Uploader = TestPrincipals.Alice;

  /// <summary>The default caller tokens.</summary>
  public static readonly string[] CallerTokens = ["user_alice"];

  /// <summary>The fake time the harness starts at.</summary>
  public static readonly DateTimeOffset Start = new(2026, 12, 19, 14, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private int _fileCounter;

  public IngestionHarness()
  {
    Upload = CreateUploadService(Storage);
  }

  public ScriniumDbContext Db => _database.Context;

  public InMemoryStorage Storage { get; } = new();

  public CountingDocumentNumberAllocator Numbers { get; } = new(first: 10423);

  public FakeTimeProvider Time { get; } = new(Start);

  public SequentialIdGenerator Ids { get; } = new();

  public RecordingLogger<IngestionPipeline> PipelineLogger { get; } = new();

  public DocumentIngestionService Upload { get; }

  public IngestionJobRepository Jobs => new(Db, Time);

  /// <summary>Makes an upload service with the given storage and, optionally, another number allocator.</summary>
  public DocumentIngestionService CreateUploadService(IStorageService storage, IDocumentNumberAllocator? numbers = null) =>
    new(
      Db,
      storage,
      new BundleRepository(Db),
      new SourceFileRepository(Db),
      new OutboxRepository(Db, Ids, Time),
      new AclRepository(Db, Ids),
      Jobs,
      numbers ?? Numbers,
      new TagRepository(Db, Ids, TestActors.PersonOrigin, Time),
      new AccessTagRepository(Db, Ids, TestActors.PersonOrigin, Time),
      new DocumentTypeRepository(Db, Ids, TestActors.PersonOrigin, Time),
      new StatusRepository(Db, Ids, TestActors.PersonOrigin, Time),
      Ids,
      TestActors.PersonOrigin,
      Time,
      NullLogger<DocumentIngestionService>.Instance);

  /// <summary>The fake splitter the pipeline uses unless another is given.</summary>
  public FakeDocumentSplitter Splitter { get; } = new();

  /// <summary>The fake converter the pipeline uses unless another is given.</summary>
  public FakeDocumentConverter Converter { get; } = new();

  /// <summary>The fake page-text extractor the pipeline uses unless another is given.</summary>
  public FakePageTextExtractor PageTexts { get; } = new();

  /// <summary>The fake barcode reader the pipeline uses (ING-8); it finds nothing unless a test adds barcodes.</summary>
  public FakePageBarcodeReader Barcodes { get; } = new();

  /// <summary>The fake OCR the pipeline uses unless another is given.</summary>
  public FakePageOcr Ocr { get; } = new();

  /// <summary>The fake straightener the pipeline uses (ING-10); it makes no copy unless a test gives it one.</summary>
  public FakePageStraightener Straightener { get; } = new();

  /// <summary>The fake OCR text layer writer the pipeline uses (VIEW-2).</summary>
  public FakeOcrTextLayerWriter LayerWriter { get; } = new();

  /// <summary>
  /// Makes a pipeline with <see cref="Splitter"/>, <see cref="Converter"/>, <see cref="PageTexts"/>, <see cref="Ocr"/>,
  /// a pass-through preparer and the mock metadata extractor unless others are given.
  /// </summary>
  public IngestionPipeline CreatePipeline(
    IDocumentSplitter? splitter = null,
    IFileMetadataExtractor? extractor = null,
    IStorageService? storage = null,
    int maxAttempts = IngestionRetry.MaxAttempts,
    IDocumentConverter? converter = null,
    IConversionInputPreparer? preparer = null,
    IPageTextExtractor? pageTextExtractor = null,
    IPageOcr? ocr = null,
    OcrOptions? ocrOptions = null,
    OcrGate? ocrGate = null,
    BarcodeOptions? barcodeOptions = null)
  {
    IOptions<ProcessingOptions> options = Options.Create(new ProcessingOptions { MaxAttempts = maxAttempts, Ocr = ocrOptions ?? new OcrOptions(), Barcodes = barcodeOptions ?? new BarcodeOptions() });
    IDocumentSplitter pageSplitter = splitter ?? Splitter;
    IStorageService blobs = storage ?? Storage;
    SourceFileRepository sourceFiles = new(Db);
    BundleRepository bundles = new(Db);
    SheetRepository sheets = new(Db);
    OutboxRepository outbox = new(Db, Ids, Time);
    IngestionJobRepository jobs = Jobs;
    return new IngestionPipeline(
      Db,
      jobs,
      sourceFiles,
      new ConvertStage(Db, blobs, sourceFiles, jobs, preparer ?? new PassThroughConversionInputPreparer(), converter ?? Converter, Ids, options, NullLogger<ConvertStage>.Instance),
      new SplitStage(Db, blobs, sourceFiles, jobs, pageSplitter, new RenditionUploadGate(options), options),
      new ExtractStage(Db, blobs, sourceFiles, jobs, extractor ?? new MockFileMetadataExtractor(), pageTextExtractor ?? PageTexts, Time, options, NullLogger<ExtractStage>.Instance),
      new BarcodeStage(Db, blobs, sourceFiles, jobs, Barcodes, options, NullLogger<BarcodeStage>.Instance),
      new OcrStage(Db, blobs, sourceFiles, jobs, ocr ?? Ocr, Straightener, pageSplitter, LayerWriter, ocrGate ?? new OcrGate(options), Time, options, NullLogger<OcrStage>.Instance),
      new AttachStage(Db, sourceFiles, bundles, sheets, outbox, jobs, Ids, new FixedRequestOrigin(TestActors.System), Time, options),
      Time,
      options,
      PipelineLogger);
  }

  /// <summary>Makes the Split stage on its own, storing renditions through <paramref name="gate"/>.</summary>
  public SplitStage CreateSplitStage(RenditionUploadGate gate) =>
    new(Db, Storage, new SourceFileRepository(Db), Jobs, Splitter, gate, Options.Create(new ProcessingOptions()));

  /// <summary>Makes the Ocr stage on its own, with the harness's fakes, its own job repository unless one is given, and <paramref name="gate"/>.</summary>
  public OcrStage CreateOcrStage(OcrGate gate, IIngestionJobRepository? jobs = null, TimeProvider? time = null) =>
    new(Db, Storage, new SourceFileRepository(Db), jobs ?? Jobs, Ocr, Straightener, Splitter, LayerWriter, gate, time ?? Time, Options.Create(new ProcessingOptions()), NullLogger<OcrStage>.Instance);

  /// <summary>Uploads a scan (an image file) with <paramref name="pages"/> pages and claims its job.</summary>
  public async Task<IngestionJob> ClaimScanAsync(int pages)
  {
    Splitter.Pages = pages;
    await UploadAsync("scan.tif", contentType: ContentTypes.Tiff);
    return await Jobs.ClaimAsync(Worker, TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken)
      ?? throw new InvalidOperationException("No job to claim.");
  }

  /// <summary>Uploads a file; different content per call by default, so uploads are not de-duplicated by accident.</summary>
  public async Task<IngestionAccepted> UploadAsync(string fileName, Identity? bundleId = null, string[]? tokens = null, byte[]? content = null, Identity? uploadedBy = null, string contentType = ContentTypes.Pdf)
  {
    content ??= Encoding.UTF8.GetBytes("%PDF-1.4 file " + Interlocked.Increment(ref _fileCounter));
    using (MemoryStream stream = new(content))
    {
      string[] callerTokens = tokens ?? CallerTokens;
      return await Upload.IngestDocumentAsync(stream, fileName, contentType, bundleId, new Uploader(uploadedBy ?? Uploader, callerTokens, AccessEntry.ForTokens(callerTokens, AccessLevel.Manage, AclSource.UploadDefault)), TestContext.Current.CancellationToken);
    }
  }

  /// <summary>Claims and runs due jobs until none is due.</summary>
  /// <returns>How many claims were made.</returns>
  public async Task<int> ProcessAllAsync(IngestionPipeline? pipeline = null)
  {
    IngestionPipeline runner = pipeline ?? CreatePipeline();
    int claims = 0;
    while (await runner.ProcessNextAsync(Worker, TestContext.Current.CancellationToken))
    {
      claims++;
      if (claims > 100)
      {
        throw new InvalidOperationException("The pipeline keeps claiming jobs.");
      }
    }

    Db.ChangeTracker.Clear();
    return claims;
  }

  /// <summary>Uploads and processes a file; returns the bundle id.</summary>
  public async Task<Identity> IngestAsync(string fileName, Identity? bundleId = null, string[]? tokens = null, byte[]? content = null, Identity? uploadedBy = null)
  {
    IngestionAccepted accepted = await UploadAsync(fileName, bundleId, tokens, content, uploadedBy);
    await ProcessAllAsync();
    return accepted.BundleId;
  }

  public void Dispose() => _database.Dispose();
}