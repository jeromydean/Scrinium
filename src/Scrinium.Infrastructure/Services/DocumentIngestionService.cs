using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Audit;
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
/// Accepts an upload: stores the file once as a source file (or reuses an identical one), creates the
/// bundle with its ACL and document number for a new upload, and queues an <see cref="IngestionJob"/>
/// that a processing worker turns into sheets later (<see cref="Processing.IngestionPipeline"/>). The
/// blob is stored before the transaction, so the transaction is short and holds no connection during
/// the upload to storage.
/// </summary>
public sealed partial class DocumentIngestionService : IDocumentIngestionService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storageService;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISourceFileRepository _sourceFileRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IIngestionJobRepository _jobRepository;
  private readonly IDocumentNumberAllocator _documentNumberAllocator;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<DocumentIngestionService> _logger;

  public DocumentIngestionService(
      ScriniumDbContext dbContext,
      IStorageService storageService,
      IBundleRepository bundleRepository,
      ISourceFileRepository sourceFileRepository,
      IOutboxRepository outboxRepository,
      IAclRepository aclRepository,
      IIngestionJobRepository jobRepository,
      IDocumentNumberAllocator documentNumberAllocator,
      IIdGenerator idGenerator,
      IRequestOrigin origin,
      TimeProvider timeProvider,
      ILogger<DocumentIngestionService> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storageService);
    ArgumentNullException.ThrowIfNull(bundleRepository);
    ArgumentNullException.ThrowIfNull(sourceFileRepository);
    ArgumentNullException.ThrowIfNull(outboxRepository);
    ArgumentNullException.ThrowIfNull(aclRepository);
    ArgumentNullException.ThrowIfNull(jobRepository);
    ArgumentNullException.ThrowIfNull(documentNumberAllocator);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);

    _dbContext = dbContext;
    _storageService = storageService;
    _bundleRepository = bundleRepository;
    _sourceFileRepository = sourceFileRepository;
    _outboxRepository = outboxRepository;
    _aclRepository = aclRepository;
    _jobRepository = jobRepository;
    _documentNumberAllocator = documentNumberAllocator;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  public async Task<IngestionAccepted> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, Uploader uploader, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
    ArgumentNullException.ThrowIfNull(uploader);
    ArgumentNullException.ThrowIfNull(uploader.PrincipalId);

    ArgumentNullException.ThrowIfNull(uploader.NewBundleEntries);
    List<AccessEntry> newBundleEntries = uploader.NewBundleEntries
      .Where(e => !string.IsNullOrWhiteSpace(e.Token))
      .DistinctBy(e => e.Token, StringComparer.Ordinal)
      .ToList();
    if (bundleId is null && newBundleEntries.Count == 0)
    {
      // Without entries a new bundle would be invisible to everyone.
      throw new ArgumentException("A new bundle needs at least one ACL entry.", nameof(uploader));
    }

    if (fileStream.CanSeek && fileStream.Length > UploadValidator.MaxFileSizeBytes)
    {
      throw new ArgumentException("File size exceeds the limit of 50MB.", nameof(fileStream));
    }

    // The file is read twice (hash, upload), so it must be seekable.
    Stream content = fileStream.CanSeek ? fileStream : await BufferAsync(fileStream, ct);
    try
    {
      if (content.Length > UploadValidator.MaxFileSizeBytes)
      {
        throw new ArgumentException("File size exceeds the limit of 50MB.", nameof(fileStream));
      }

      // One timestamp per upload: every sheet of this upload gets the same UploadedAt.
      Upload upload = new(_timeProvider.GetUtcNow(), uploader.PrincipalId, PrincipalTokens.Normalize(uploader.Tokens), newBundleEntries);
      return await AcceptSeekableAsync(content, fileName, contentType, bundleId, upload, ct);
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

  private async Task<IngestionAccepted> AcceptSeekableAsync(Stream content, string fileName, string contentType, Identity? bundleId, Upload upload, CancellationToken ct)
  {
    // Checked before anything is stored, so a forbidden append leaves no blob behind.
    Bundle? existingBundle = bundleId is null ? null : await GetWritableBundleAsync(bundleId, upload.Tokens, ct);

    content.Position = 0;
    string contentHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, ct));
    content.Position = 0;

    // The same file uploaded again is stored once, whatever its status: a job waits for it if needed.
    SourceFile? existingFile = await _sourceFileRepository.FindOriginalByContentHashAsync(contentHash, ct);
    SourceFile? newFile = existingFile is null
      ? SourceFile.CreateOriginal(_idGenerator.NewId(), await _storageService.UploadBlobAsync(content, contentType, ct), fileName, contentType, content.Length, contentHash)
      : null;

    try
    {
      using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
      {
        Bundle bundle = existingBundle ?? await CreateBundleAsync(upload, ct);

        if (newFile is not null)
        {
          await _sourceFileRepository.AddAsync(newFile, ct);
        }

        // No bundle lock: the upload adds no sheets. The job's Attach stage takes it.
        SourceFile sourceFile = newFile ?? existingFile ?? throw new InvalidOperationException("No source file for the upload.");
        Identity sourceFileId = sourceFile.Id;

        // The stored type decides whether the job starts by converting the file (CONV-1).
        IngestionJob job = IngestionJob.Create(_idGenerator.NewId(), sourceFileId, bundle.Id, ownsSourceFile: newFile is not null, sourceFile.ContentType, upload.At, upload.By);
        await _jobRepository.AddAsync(job, ct);

        await transaction.CommitAsync(ct);
        LogUploadAccepted(_logger, job.Id.Value, bundle.Id.Value, sourceFileId.Value, job.OwnsSourceFile);
        return new IngestionAccepted(job.Id, bundle.Id, bundle.DocumentNumber);
      }
    }
    catch (Exception)
    {
      // The transaction rolled back with its disposal; remove the blob nothing refers to.
      if (newFile is not null)
      {
        await DeleteBlobAsync(newFile.BlobKey);
      }

      throw;
    }
  }

  // Uploading into a bundle needs Write. A bundle the caller can't see at all is "not found", as everywhere.
  private async Task<Bundle> GetWritableBundleAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct)
  {
    Bundle? bundle = await _bundleRepository.GetByIdAsync(bundleId, ct);
    AccessLevel? level = bundle is null ? null : AccessDecision.LevelFor(bundle.AccessEntries, callerTokens);
    if (bundle is null || level is null)
    {
      throw new KeyNotFoundException($"Bundle {bundleId} does not exist.");
    }

    if (!AccessDecision.Allows(level, AccessLevel.Write))
    {
      throw new UnauthorizedAccessException($"No Write access to bundle {bundleId}.");
    }

    return bundle;
  }

  private async Task<Bundle> CreateBundleAsync(Upload upload, CancellationToken ct)
  {
    long documentNumber = await _documentNumberAllocator.NextAsync(ct);
    Bundle bundle = Bundle.Create(_idGenerator.NewId(), documentNumber, upload.At, upload.By);
    bundle.SetAccess(upload.NewBundleEntries);
    await _bundleRepository.AddAsync(bundle, ct);

    // The bundle's ACL decides access to all of its sheets: these tokens see the whole bundle, or none of it.
    await _aclRepository.AddAsync(bundle.Id, upload.NewBundleEntries, upload.At, upload.By, ct);

    // The event carries the upload's own instant.
    Actor actor = await _origin.GetActorAsync(ct);
    await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundle.Id), upload.At.UtcDateTime, actor, upload.At), ct);
    return bundle;
  }

  private static async Task<MemoryStream> BufferAsync(Stream stream, CancellationToken ct)
  {
    MemoryStream buffer = new();
    await stream.CopyToAsync(buffer, ct);
    buffer.Position = 0;
    return buffer;
  }

  private async Task DeleteBlobAsync(string blobKey)
  {
    try
    {
      await _storageService.DeleteBlobAsync(blobKey, CancellationToken.None);
    }
    catch (Exception ex)
    {
      // Best effort: the original failure is rethrown by the caller.
      LogBlobCleanupFailed(_logger, ex, blobKey);
    }
  }

  /// <summary>The upload facts every new sheet of one upload shares.</summary>
  private sealed record Upload(DateTimeOffset At, Identity By, IReadOnlyList<string> Tokens, IReadOnlyList<AccessEntry> NewBundleEntries);

  [LoggerMessage(Level = LogLevel.Information, Message = "Upload accepted as ingestion job {JobId} for bundle {BundleId} (source file {SourceFileId}, owns it: {OwnsSourceFile})")]
  private static partial void LogUploadAccepted(ILogger logger, Guid jobId, Guid bundleId, Guid sourceFileId, bool ownsSourceFile);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete orphaned blob {BlobKey} after a failed upload")]
  private static partial void LogBlobCleanupFailed(ILogger logger, Exception exception, string blobKey);
}