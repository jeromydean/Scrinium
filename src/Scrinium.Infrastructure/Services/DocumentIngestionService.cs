using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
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
  /// <summary>The message for a type or tags sent while appending to a document.</summary>
  public const string PropertiesWhenAppendingMessage = "A document type and tags can only be set on a new document, not when adding a file to one.";

  /// <summary>The message for an unknown tag sent with an upload.</summary>
  public const string UnknownTagMessage = "A tag doesn't exist.";

  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storageService;
  private readonly IBundleRepository _bundleRepository;
  private readonly ISourceFileRepository _sourceFileRepository;
  private readonly IOutboxRepository _outboxRepository;
  private readonly IAclRepository _aclRepository;
  private readonly IIngestionJobRepository _jobRepository;
  private readonly IDocumentNumberAllocator _documentNumberAllocator;
  private readonly ITagRepository _tagRepository;
  private readonly IAccessTagRepository _accessTagRepository;
  private readonly IDocumentTypeRepository _documentTypeRepository;
  private readonly IStatusRepository _statusRepository;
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
      ITagRepository tagRepository,
      IAccessTagRepository accessTagRepository,
      IDocumentTypeRepository documentTypeRepository,
      IStatusRepository statusRepository,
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
    ArgumentNullException.ThrowIfNull(tagRepository);
    ArgumentNullException.ThrowIfNull(accessTagRepository);
    ArgumentNullException.ThrowIfNull(documentTypeRepository);
    ArgumentNullException.ThrowIfNull(statusRepository);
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
    _tagRepository = tagRepository;
    _accessTagRepository = accessTagRepository;
    _documentTypeRepository = documentTypeRepository;
    _statusRepository = statusRepository;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  public Task<IngestionAccepted> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, Uploader uploader, CancellationToken ct = default) =>
    IngestDocumentAsync(fileStream, fileName, contentType, bundleId, uploader, UploadProperties.None, ct);

  public async Task<IngestionAccepted> IngestDocumentAsync(Stream fileStream, string fileName, string contentType, Identity? bundleId, Uploader uploader, UploadProperties properties, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentNullException.ThrowIfNull(properties);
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

    // Checked before anything is stored, so a refused type or tag leaves no blob behind.
    (IReadOnlyList<Identity> tagIds, IReadOnlyList<AccessTagRule> accessRules) = await CheckPropertiesAsync(bundleId, uploader, newBundleEntries, properties, ct);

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
      return await AcceptSeekableAsync(content, fileName, contentType, bundleId, upload, properties.DocumentTypeId, tagIds, accessRules, ct);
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

  private async Task<IngestionAccepted> AcceptSeekableAsync(Stream content, string fileName, string contentType, Identity? bundleId, Upload upload, Identity? documentTypeId, IReadOnlyList<Identity> tagIds, IReadOnlyList<AccessTagRule> accessRules, CancellationToken ct)
  {
    // Checked before anything is stored, so a forbidden append leaves no blob behind.
    Bundle? existingBundle = bundleId is null ? null : await GetWritableBundleAsync(bundleId, upload.Tokens, ct);

    content.Position = 0;
    string contentHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, ct));
    content.Position = 0;

    // The same file uploaded again is stored once, whatever its status: a job waits for it if needed.
    SourceFile? existingFile = await _sourceFileRepository.FindOriginalByContentHashAsync(contentHash, ct);
    SourceFile? newFile = existingFile is null
      ? await StoreOriginalAsync(content, fileName, contentType, contentHash, ct)
      : null;

    try
    {
      using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
      {
        Bundle bundle = existingBundle ?? await CreateBundleAsync(upload, documentTypeId, tagIds, accessRules, ct);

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

  // The source file's id makes its blob key.
  private async Task<SourceFile> StoreOriginalAsync(Stream content, string fileName, string contentType, string contentHash, CancellationToken ct)
  {
    Identity id = _idGenerator.NewId();
    string blobKey = SourceFileKeys.For(id);
    await _storageService.PutBlobAsync(blobKey, content, contentType, ct);
    return SourceFile.CreateOriginal(id, blobKey, fileName, contentType, content.Length, contentHash);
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

  // The type and tags chosen at upload (POC-5): only for a new document; unknown or archived entries are invalid; each
  // tag goes through the policy with the level the uploader gets on the new bundle (Manage for a person, none for a
  // service). Returns the distinct tag ids and the rules of the Access tags among them (POC-5b).
  private async Task<(IReadOnlyList<Identity> TagIds, IReadOnlyList<AccessTagRule> AccessRules)> CheckPropertiesAsync(Identity? bundleId, Uploader uploader, IReadOnlyList<AccessEntry> newBundleEntries, UploadProperties properties, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(properties.TagIds);
    List<Identity> tagIds = properties.TagIds.Distinct().ToList();
    if (properties.DocumentTypeId is null && tagIds.Count == 0)
    {
      return ([], []);
    }

    if (bundleId is not null)
    {
      throw new UploadPropertiesRejectedException(PropertiesWhenAppendingMessage, forbidden: false);
    }

    if (properties.DocumentTypeId is { } typeId && await _documentTypeRepository.GetAsync(typeId, ct) is not { IsArchived: false })
    {
      throw new UploadPropertiesRejectedException(BundlePropertiesService.BadDocumentTypeMessage, forbidden: false);
    }

    IReadOnlyList<Tag> tags = await _tagRepository.GetManyAsync(tagIds, ct);
    if (tags.Count != tagIds.Count)
    {
      throw new UploadPropertiesRejectedException(UnknownTagMessage, forbidden: false);
    }

    if (tags.Any(t => t.IsArchived))
    {
      throw new UploadPropertiesRejectedException(BundlePropertiesService.ArchivedTagMessage, forbidden: false);
    }

    IReadOnlyDictionary<Identity, AccessTagRule> rules = await _accessTagRepository.GetRulesAsync(tags.Where(t => t.IsAccess).Select(t => t.Id).ToList(), ct);
    AccessLevel? level = AccessDecision.LevelFor(newBundleEntries, uploader.Tokens);
    foreach (Tag tag in tags)
    {
      TagChangeDecision decision = TagChangePolicy.Allows(tag, rules.GetValueOrDefault(tag.Id), TagChange.Add, level, uploader.Tokens);
      if (!decision.Allowed)
      {
        throw new UploadPropertiesRejectedException(decision.Reason ?? TagChangePolicy.ReadOnlyReason, forbidden: true);
      }
    }

    return (tagIds, tagIds.Where(rules.ContainsKey).Select(id => rules[id]).ToList());
  }

  private async Task<Bundle> CreateBundleAsync(Upload upload, Identity? documentTypeId, IReadOnlyList<Identity> tagIds, IReadOnlyList<AccessTagRule> accessRules, CancellationToken ct)
  {
    long documentNumber = await _documentNumberAllocator.NextAsync(ct);
    Bundle bundle = Bundle.Create(_idGenerator.NewId(), documentNumber, upload.At, upload.By);

    // Access tags chosen at upload grant in the creating transaction (POC-5b), one access event per tag.
    IReadOnlyList<AccessEntry> rows = upload.NewBundleEntries;
    List<BundleAccessChange> accessChanges = [];
    foreach (AccessTagRule rule in accessRules)
    {
      AccessRowChange rowChange = AccessTagRows.ForAdd(rule, rows);
      if (rowChange.Changed)
      {
        rows = rowChange.Entries;
        accessChanges.Add(new BundleAccessChange(bundle.Id.Value, rule.TagId.Value, BundleAccessCause.TagAdded, rowChange.Added.Select(AclRowValues.From).ToList(), []));
      }
    }

    bundle.SetAccess(rows);

    // The uploader's choice counts as their change (version 2, changed by them); setting nothing changes nothing.
    // The type brings its starting status (WORK-1).
    Identity? statusId = StatusRules.AfterTypeChange(null, await _statusRepository.ListForTypeAsync(documentTypeId, ct));
    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(BundlePropertiesChange.OfDocumentType(documentTypeId) with { SetsStatus = true, StatusId = statusId }, upload.At, upload.By);
    bundle.SetTags(tagIds);
    await _bundleRepository.AddAsync(bundle, ct);

    // The bundle's ACL decides access to all of its sheets: these tokens see the whole bundle, or none of it.
    await _aclRepository.AddAsync(bundle.Id, rows, upload.At, upload.By, ct);
    await _dbContext.BundleTags.AddRangeAsync(tagIds.Select(t => BundleTag.Create(bundle.Id, t, upload.At, upload.By)), ct);

    // The events carry the upload's own instant. BundleIndexed finds no sheets yet; the indexer reads the
    // properties when the sheets arrive, so the type and tags need no index message of their own.
    Actor actor = await _origin.GetActorAsync(ct);
    await AddEventAsync(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundle.Id), actor, upload.At, ct);
    if (changes.Count > 0)
    {
      await AddEventAsync(OutboxMessageTypes.BundlePropertiesChanged, OutboxPayload.For(new BundlePropertiesChanged(bundle.Id.Value, bundle.PropertiesVersion, changes)), actor, upload.At, ct);
    }

    foreach (Identity tagId in tagIds)
    {
      await AddEventAsync(OutboxMessageTypes.BundleTagged, OutboxPayload.For(new BundleTagChanged(bundle.Id.Value, tagId.Value)), actor, upload.At, ct);
    }

    foreach (BundleAccessChange accessChange in accessChanges)
    {
      await AddEventAsync(OutboxMessageTypes.BundleAccessChanged, OutboxPayload.For(accessChange), actor, upload.At, ct);
    }

    return bundle;
  }

  private async Task AddEventAsync(string type, string payload, Actor actor, DateTimeOffset at, CancellationToken ct) =>
    await _outboxRepository.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, at.UtcDateTime, actor, at), ct);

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