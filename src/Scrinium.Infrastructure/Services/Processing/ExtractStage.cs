using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Extract"/> stage: extracts the file's metadata (always filtered by
/// <see cref="FileMetadataPolicy"/>), then marks the file ready, together with its PDF conversion if it has
/// one. Metadata is always read from, and stored on, the original. Metadata is optional: an extractor
/// failure is logged and the file is stored without it, as before staged ingestion.
/// </summary>
public sealed partial class ExtractStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IFileMetadataExtractor _extractor;
  private readonly ProcessingOptions _options;
  private readonly ILogger<ExtractStage> _logger;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public ExtractStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IFileMetadataExtractor extractor,
    IOptions<ProcessingOptions> options,
    ILogger<ExtractStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(extractor);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _extractor = extractor;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing.</exception>
  /// <exception cref="InvalidOperationException">The file needs a conversion it does not have.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");

    IReadOnlyList<MetadataEntry> entries;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
    {
      entries = await ExtractAsync(content, file, ct);
    }

    List<SourceFileMetadata> rows = entries
      .Select((entry, ordinal) => SourceFileMetadata.Create(file.Id, ordinal, entry.Key, entry.Value))
      .ToList();

    SourceFile pagesFile = await PagesFile.GetAsync(_sourceFiles, file, ct);

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.ReplaceMetadataAsync(file.Id, rows, ct);
      file.MarkReady();
      await _sourceFiles.UpdateAsync(file, ct);
      if (!ReferenceEquals(pagesFile, file))
      {
        pagesFile.MarkReady();
        await _sourceFiles.UpdateAsync(pagesFile, ct);
      }

      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStages.Next(IngestionStage.Extract), _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  private async Task<IReadOnlyList<MetadataEntry>> ExtractAsync(Stream content, SourceFile file, CancellationToken ct)
  {
    IReadOnlyList<MetadataEntry> extracted;
    try
    {
      extracted = await _extractor.ExtractAsync(content, file.FileName, file.ContentType, ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // Metadata is optional: a file whose metadata can't be read is still stored.
      LogMetadataExtractionFailed(_logger, ex, file.Id.Value);
      return [];
    }

    // Always applied here, so no extractor can store location data or invalid keys.
    IReadOnlyList<MetadataEntry> entries = FileMetadataPolicy.Apply(extracted, out int droppedOverLimit);
    if (droppedOverLimit > 0)
    {
      LogMetadataPairsDropped(_logger, droppedOverLimit, file.Id.Value, FileMetadataPolicy.MaxPairs);
    }

    return entries;
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not extract the metadata of source file {SourceFileId}; it is stored without metadata")]
  private static partial void LogMetadataExtractionFailed(ILogger logger, Exception exception, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped {DroppedCount} metadata pairs of source file {SourceFileId} over the limit of {MaxPairs}")]
  private static partial void LogMetadataPairsDropped(ILogger logger, int droppedCount, Guid sourceFileId, int maxPairs);
}