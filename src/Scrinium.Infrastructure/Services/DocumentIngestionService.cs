using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services;

/// <summary>
/// Splits a document into sheets, stores their assets, and records metadata, ACLs and
/// outbox messages in a single database transaction.
/// </summary>
public sealed partial class DocumentIngestionService : IDocumentIngestionService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storageService;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISheetRepository _sheetRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IDocumentSplitter _splitter;
  private readonly ILogger<DocumentIngestionService> _logger;

  public DocumentIngestionService(
      ScriniumDbContext dbContext,
      IStorageService storageService,
      IBundleRepository bundleRepository,
      ISheetRepository sheetRepository,
      IOutboxRepository outboxRepository,
      IAclRepository aclRepository,
      IDocumentSplitter splitter,
      ILogger<DocumentIngestionService> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storageService);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(sheetRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(logger);

    _dbContext = dbContext;
    _storageService = storageService;
    _bundleRepository = bundleRepository;
    _sheetRepository = sheetRepository;
    _outboxRepository = outboxRepository;
    _aclRepository = aclRepository;
    _splitter = splitter;
    _logger = logger;
  }

  public async Task<Identity> IngestDocumentAsync(Stream fileStream, string fileName, Identity? bundleId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentNullException.ThrowIfNull(tokens);

    List<string> callerTokens = tokens
      .Where(t => !string.IsNullOrWhiteSpace(t))
      .Distinct(StringComparer.Ordinal)
      .ToList();
    if (callerTokens.Count == 0)
    {
      // Without tokens the document would get no ACL and be invisible to everyone.
      throw new ArgumentException("At least one access token is required.", nameof(tokens));
    }

    if (fileStream.CanSeek && fileStream.Length > UploadValidator.MaxFileSizeBytes)
    {
      throw new ArgumentException("File size exceeds the limit of 50MB.", nameof(fileStream));
    }

    List<string> uploadedBlobKeys = [];

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      try
      {
        Bundle bundle = await GetOrCreateBundleAsync(bundleId, fileName, callerTokens, ct);
        int sequenceNumber = await GetNextSequenceNumberAsync(bundle.Id, ct);

        IEnumerable<PageAssets> pageAssets = await _splitter.SplitDocumentAsync(fileStream, fileName, ct);
        foreach (PageAssets asset in pageAssets)
        {
          string contentType = ContentTypes.FromExtension(asset.Extension);
          string highResKey = await UploadAsync(asset.GetHighResStreamAsync, contentType, uploadedBlobKeys, ct);
          string previewKey = await UploadAsync(asset.GetPreviewStreamAsync, contentType, uploadedBlobKeys, ct);
          string thumbKey = await UploadAsync(asset.GetThumbnailStreamAsync, contentType, uploadedBlobKeys, ct);

          Sheet sheet = new(Identity.New(), bundle.Id, sequenceNumber++, asset.SizeBytes, bundle.Id);
          sheet.SetBlobKey(highResKey);
          sheet.SetPreviewBlobKey(previewKey);
          sheet.SetThumbnailBlobKey(thumbKey);

          await _sheetRepository.AddAsync(sheet, ct);

          // Sheets inherit the ACL of the bundle they are added to.
          await _aclRepository.AddAsync(sheet.Id, bundle.AllowedAccessTokens, ct);
          await _outboxRepository.AddAsync(
            new OutboxMessage(Identity.New(), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(sheet.Id)), ct);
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

  private async Task<Bundle> GetOrCreateBundleAsync(Identity? bundleId, string fileName, List<string> callerTokens, CancellationToken ct)
  {
    if (bundleId is not null)
    {
      Bundle bundle = await _bundleRepository.GetByIdAsync(bundleId, ct)
        ?? throw new KeyNotFoundException($"Bundle {bundleId} does not exist.");

      if (!bundle.AllowedAccessTokens.Intersect(callerTokens, StringComparer.Ordinal).Any())
      {
        throw new UnauthorizedAccessException($"No access to bundle {bundleId}.");
      }

      return bundle;
    }

    string name = fileName.Length > Bundle.MaxNameLength ? fileName[..Bundle.MaxNameLength] : fileName;
    Bundle created = new(Identity.New(), name);
    created.SetAllowedAccessTokens(callerTokens);

    await _bundleRepository.AddAsync(created, ct);
    await _aclRepository.AddAsync(created.Id, callerTokens, ct);
    await _outboxRepository.AddAsync(
      new OutboxMessage(Identity.New(), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(created.Id)), ct);

    return created;
  }

  private async Task<int> GetNextSequenceNumberAsync(Identity bundleId, CancellationToken ct)
  {
    IEnumerable<Sheet> existing = await _sheetRepository.GetByBundleIdAsync(bundleId, ct);
    return existing.Select(s => s.SequenceNumber).DefaultIfEmpty(0).Max() + 1;
  }

  private async Task<string> UploadAsync(
    Func<CancellationToken, Task<Stream>> openStream,
    string contentType,
    List<string> uploadedBlobKeys,
    CancellationToken ct)
  {
    using (Stream stream = await openStream(ct))
    {
      string key = await _storageService.UploadBlobAsync(stream, contentType, ct);
      uploadedBlobKeys.Add(key);
      return key;
    }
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

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete orphaned blob {BlobKey} after a failed ingestion")]
  private static partial void LogBlobCleanupFailed(ILogger logger, Exception exception, string blobKey);
}