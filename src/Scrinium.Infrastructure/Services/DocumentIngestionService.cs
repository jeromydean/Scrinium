using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>
/// Stores an uploaded file once as a source file, pre-renders its pages (thumbnail, preview and a
/// single-page PDF viewing copy) and the text of each page, and records one sheet per page, the
/// bundle with its ACL (for a new bundle), and outbox messages in a single database transaction.
/// Appending to a bundle locks its row first, so two uploads into one bundle take turns.
/// </summary>
public sealed partial class DocumentIngestionService : IDocumentIngestionService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storageService;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISheetRepository _sheetRepository;
  private readonly ISourceFileRepository _sourceFileRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IDocumentSplitter _splitter;
  private readonly IFileMetadataExtractor _metadataExtractor;
  private readonly IDocumentNumberAllocator _documentNumberAllocator;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<DocumentIngestionService> _logger;

  public DocumentIngestionService(
      ScriniumDbContext dbContext,
      IStorageService storageService,
      IBundleRepository bundleRepository,
      ISheetRepository sheetRepository,
      ISourceFileRepository sourceFileRepository,
      IOutboxRepository outboxRepository,
      IAclRepository aclRepository,
      IDocumentSplitter splitter,
      IFileMetadataExtractor metadataExtractor,
      IDocumentNumberAllocator documentNumberAllocator,
      IIdGenerator idGenerator,
      TimeProvider timeProvider,
      ILogger<DocumentIngestionService> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storageService);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(sourceFileRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(metadataExtractor);
    ArgumentNullException.ThrowIfNull(documentNumberAllocator);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);

    _dbContext = dbContext;
    _storageService = storageService;
    _bundleRepository = bundleRepository;
    _sheetRepository = sheetRepository;
    _sourceFileRepository = sourceFileRepository;
    _outboxRepository = outboxRepository;
    _aclRepository = aclRepository;
    _splitter = splitter;
    _metadataExtractor = metadataExtractor;
    _documentNumberAllocator = documentNumberAllocator;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  public async Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, IEnumerable<string> tokens, string uploadedBy, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentException.ThrowIfNullOrWhiteSpace(uploadedBy);
    if (uploadedBy.Length > Sheet.MaxUploadedByLength)
    {
      throw new ArgumentException($"The uploader cannot be longer than {Sheet.MaxUploadedByLength} characters.", nameof(uploadedBy));
    }

    IReadOnlyList<string> callerTokens = AccessTokens.Normalize(tokens);
    if (callerTokens.Count == 0)
    {
      // Without tokens a new bundle would get no ACL and be invisible to everyone.
      throw new ArgumentException("At least one access token is required.", nameof(tokens));
    }

    if (fileStream.CanSeek && fileStream.Length > UploadValidator.MaxFileSizeBytes)
    {
      throw new ArgumentException("File size exceeds the limit of 50MB.", nameof(fileStream));
    }

    // The file is read several times (hash, upload, split, metadata), so it must be seekable.
    Stream content = fileStream.CanSeek ? fileStream : await BufferAsync(fileStream, ct);
    try
    {
      if (content.Length > UploadValidator.MaxFileSizeBytes)
      {
        throw new ArgumentException("File size exceeds the limit of 50MB.", nameof(fileStream));
      }

      // One timestamp per upload: every sheet of this upload gets the same UploadedAt.
      Upload upload = new(_timeProvider.GetUtcNow(), uploadedBy);
      return await IngestSeekableAsync(content, fileName, contentType, bundleId, callerTokens, upload, ct);
    }
    finally
    {
      // The caller owns fileStream; only dispose a buffer made here.
      if (!ReferenceEquals(content, fileStream))
      {
        await content.DisposeAsync();
      }
    }
  }

  private async Task<Identity> IngestSeekableAsync(Stream content, string fileName, string contentType, Identity? bundleId, IReadOnlyList<string> callerTokens, Upload upload, CancellationToken ct)
  {
    content.Position = 0;
    string contentHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, ct));
    content.Position = 0;

    List<string> uploadedBlobKeys = [];

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      try
      {
        Bundle? existingBundle = bundleId is null ? null : await GetAccessibleBundleAsync(bundleId, callerTokens, ct);
        SourceFile sourceFile = await GetOrStoreSourceFileAsync(content, fileName, contentType, contentHash, uploadedBlobKeys, ct);

        // PageCount is always set here: GetOrStoreSourceFileAsync only returns files with pages.
        int pageCount = sourceFile.PageCount ?? 0;
        Bundle bundle = existingBundle ?? await CreateBundleAsync(callerTokens, upload, ct);
        if (existingBundle is not null)
        {
          // Lock only now, not during the blob upload: another upload into this bundle waits here until
          // this transaction ends, then reads a position after this upload's sheets.
          await _bundleRepository.LockAsync(bundle.Id, ct);
        }

        long position = await _bundleRepository.GetNextPositionAsync(bundle.Id, ct);

        for (int sourceIndex = 0; sourceIndex < pageCount; sourceIndex++)
        {
          Sheet sheet = Sheet.Create(_idGenerator.NewId(), bundle.Id, position, sourceFile.Id, sourceIndex, upload.At, upload.By);
          await _sheetRepository.AddAsync(sheet, ct);
          await AddMessageAsync(OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheet.Id, bundle.Id), upload, ct);
          position = SheetPositions.After(position);
        }

        if (existingBundle is not null)
        {
          existingBundle.Touch(upload.At);
          await _bundleRepository.UpdateAsync(existingBundle, ct);
        }

        await transaction.CommitAsync(ct);
        return bundle.Id;
      }
      catch (Exception)
      {
        // Roll back even if the request was cancelled, then remove blobs nothing refers to.
        await transaction.RollbackAsync(CancellationToken.None);
        await DeleteBlobsAsync(uploadedBlobKeys);
        throw;
      }
    }
  }

  private async Task<Bundle> GetAccessibleBundleAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct)
  {
    Bundle bundle = await _bundleRepository.GetByIdAsync(bundleId, ct)
      ?? throw new KeyNotFoundException($"Bundle {bundleId} does not exist.");

    if (!AccessTokens.Grants(bundle.AllowedAccessTokens, callerTokens))
    {
      throw new UnauthorizedAccessException($"No access to bundle {bundleId}.");
    }

    return bundle;
  }

  private async Task<SourceFile> GetOrStoreSourceFileAsync(Stream content, string fileName, string contentType, string contentHash, List<string> uploadedBlobKeys, CancellationToken ct)
  {
    // The same file uploaded again is stored once; its pages are already rendered.
    SourceFile? existing = await _sourceFileRepository.FindOriginalByContentHashAsync(contentHash, ct);
    if (existing?.PageCount is not null)
    {
      return existing;
    }

    string blobKey = await _storageService.UploadBlobAsync(content, contentType, ct);
    uploadedBlobKeys.Add(blobKey);
    content.Position = 0;

    IReadOnlyList<PageRenditions> pages = await _splitter.SplitDocumentAsync(content, fileName, ct);
    if (pages.Count == 0)
    {
      throw new InvalidOperationException($"No pages were found in {fileName}.");
    }

    SourceFile sourceFile = SourceFile.CreateOriginal(_idGenerator.NewId(), blobKey, fileName, contentType, content.Length, contentHash, pages.Count);
    await _sourceFileRepository.AddAsync(sourceFile, ct);

    // A page whose text was not extracted (null) gets no row; an empty text means "no text on the page".
    List<PageText> pageTexts = pages
      .Select((page, sourceIndex) => page.Text is null ? null : PageText.Create(sourceFile.Id, sourceIndex, page.Text))
      .OfType<PageText>()
      .ToList();
    if (pageTexts.Count > 0)
    {
      await _sourceFileRepository.AddPageTextsAsync(pageTexts, ct);
    }

    await StoreMetadataAsync(content, sourceFile, ct);

    for (int sourceIndex = 0; sourceIndex < pages.Count; sourceIndex++)
    {
      PageRenditions page = pages[sourceIndex];
      string imageType = ContentTypes.FromExtension(page.ImageExtension);
      await PutAsync(RenditionKeys.For(sourceFile.Id, sourceIndex, RenditionKind.Page), page.OpenPageAsync, ContentTypes.Pdf, uploadedBlobKeys, ct);
      await PutAsync(RenditionKeys.For(sourceFile.Id, sourceIndex, RenditionKind.Preview), page.OpenPreviewAsync, imageType, uploadedBlobKeys, ct);
      await PutAsync(RenditionKeys.For(sourceFile.Id, sourceIndex, RenditionKind.Thumbnail), page.OpenThumbnailAsync, imageType, uploadedBlobKeys, ct);
    }

    return sourceFile;
  }

  private async Task StoreMetadataAsync(Stream content, SourceFile sourceFile, CancellationToken ct)
  {
    IReadOnlyList<MetadataEntry> extracted;
    try
    {
      content.Position = 0;
      extracted = await _metadataExtractor.ExtractAsync(content, sourceFile.FileName, sourceFile.ContentType, ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // Metadata is optional: a file whose metadata can't be read is still stored.
      LogMetadataExtractionFailed(_logger, ex, sourceFile.Id.Value);
      return;
    }

    // Always applied here, so no extractor can store location data or invalid keys.
    IReadOnlyList<MetadataEntry> entries = FileMetadataPolicy.Apply(extracted, out int droppedOverLimit);
    if (droppedOverLimit > 0)
    {
      LogMetadataPairsDropped(_logger, droppedOverLimit, sourceFile.Id.Value, FileMetadataPolicy.MaxPairs);
    }

    if (entries.Count > 0)
    {
      await _sourceFileRepository.AddMetadataAsync(
        entries.Select((entry, ordinal) => SourceFileMetadata.Create(sourceFile.Id, ordinal, entry.Key, entry.Value)),
        ct);
    }
  }

  private async Task<Bundle> CreateBundleAsync(IReadOnlyList<string> callerTokens, Upload upload, CancellationToken ct)
  {
    long documentNumber = await _documentNumberAllocator.NextAsync(ct);
    Bundle bundle = Bundle.Create(_idGenerator.NewId(), documentNumber, upload.At, upload.By);
    bundle.SetAllowedAccessTokens(callerTokens);
    await _bundleRepository.AddAsync(bundle, ct);

    // The bundle's ACL decides access to all of its sheets: these tokens see the whole bundle, or none of it.
    await _aclRepository.AddAsync(bundle.Id, callerTokens, ct);
    await AddMessageAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundle.Id), upload, ct);
    return bundle;
  }

  private async Task AddMessageAsync(string type, string payload, Upload upload, CancellationToken ct)
  {
    // The event carries the upload's own instant, like the sheets it describes.
    await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, upload.At.UtcDateTime), ct);
  }

  private async Task PutAsync(
    string blobKey,
    Func<CancellationToken, Task<Stream>> openStream,
    string contentType,
    List<string> uploadedBlobKeys,
    CancellationToken ct)
  {
    using (Stream stream = await openStream(ct))
    {
      // Record the key first: a failed PUT may still have stored part of the blob.
      uploadedBlobKeys.Add(blobKey);
      await _storageService.PutBlobAsync(blobKey, stream, contentType, ct);
    }
  }

  private static async Task<MemoryStream> BufferAsync(Stream stream, CancellationToken ct)
  {
    MemoryStream buffer = new();
    await stream.CopyToAsync(buffer, ct);
    buffer.Position = 0;
    return buffer;
  }

  private async Task DeleteBlobsAsync(List<string> blobKeys)
  {
    foreach (string key in blobKeys)
    {
      try
      {
        await _storageService.DeleteBlobAsync(key, CancellationToken.None);
      }
      catch (Exception ex)
      {
        // Best effort: the original failure is rethrown by the caller.
        LogBlobCleanupFailed(_logger, ex, key);
      }
    }
  }

  /// <summary>The upload facts every new sheet of one upload shares.</summary>
  private sealed record Upload(DateTimeOffset At, string By);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not extract the metadata of source file {SourceFileId}; it is stored without metadata")]
  private static partial void LogMetadataExtractionFailed(ILogger logger, Exception exception, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped {DroppedCount} metadata pairs of source file {SourceFileId} over the limit of {MaxPairs}")]
  private static partial void LogMetadataPairsDropped(ILogger logger, int droppedCount, Guid sourceFileId, int maxPairs);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete orphaned blob {BlobKey} after a failed ingestion")]
  private static partial void LogBlobCleanupFailed(ILogger logger, Exception exception, string blobKey);
}