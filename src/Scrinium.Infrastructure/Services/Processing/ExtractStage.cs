using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Extract"/> stage (ING-5): extracts the file's metadata (always filtered by
/// <see cref="FileMetadataPolicy"/>) and the text layer of each page (stored as
/// <see cref="PageTextSource.TextLayer"/>). Metadata is read from, and stored on, the original. Page texts are
/// read from the file whose pages became sheets (<see cref="PagesFile"/>), and only when it is a PDF; an image
/// gets no page texts, so <see cref="OcrStage"/> (ING-3), which runs next and marks the file ready, reads
/// every page that has no text or too little.
/// </summary>
/// <remarks>
/// When the extractor can't read the file (it returns nothing, or fails in a way a retry won't fix), the file is
/// stored without metadata or page texts. When the page texts don't match the page count, none are stored:
/// text on the wrong sheet is worse than none. When the extractor is down or times out
/// (<see cref="HttpRequestException"/>, <see cref="TimeoutRejectedException"/>), the stage fails and the
/// pipeline retries it. When it stays busy (<see cref="ExtractorBusyException"/>), the job is given back for
/// <see cref="IngestionRetry.WaitForExtractor"/> without using an attempt (ISSUE-18).
/// </remarks>
public sealed partial class ExtractStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IFileMetadataExtractor _extractor;
  private readonly IPageTextExtractor _pageTextExtractor;
  private readonly TimeProvider _timeProvider;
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
    IPageTextExtractor pageTextExtractor,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options,
    ILogger<ExtractStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(extractor);
    ArgumentNullException.ThrowIfNull(pageTextExtractor);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _extractor = extractor;
    _pageTextExtractor = pageTextExtractor;
    _timeProvider = timeProvider;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing.</exception>
  /// <exception cref="InvalidOperationException">The file needs a conversion it does not have.</exception>
  /// <exception cref="HttpRequestException">The extractor failed or couldn't be reached; the stage is retried.</exception>
  /// <exception cref="TimeoutRejectedException">The extractor timed out; the stage is retried.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");
    SourceFile pagesFile = await PagesFile.GetAsync(_sourceFiles, file, ct);
    bool readsPageTexts = pagesFile.ContentType == ContentTypes.Pdf;

    IReadOnlyList<MetadataEntry> entries;
    List<PageText> pageTexts = [];
    try
    {
      using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
      {
        entries = await ExtractMetadataAsync(content, file, ct);
        if (readsPageTexts && ReferenceEquals(pagesFile, file))
        {
          content.Position = 0;
          pageTexts = await ExtractPageTextsAsync(content, pagesFile, ct);
        }
      }

      if (readsPageTexts && !ReferenceEquals(pagesFile, file))
      {
        using (MemoryStream pdf = await SourceBlobs.ReadAsync(_storage, pagesFile, ct))
        {
          pageTexts = await ExtractPageTextsAsync(pdf, pagesFile, ct);
        }
      }
    }
    catch (ExtractorBusyException ex)
    {
      // Nothing was stored yet: the next run reads the metadata and the texts again.
      LogExtractorBusy(_logger, ex, file.Id.Value, IngestionRetry.WaitForExtractor);
      DateTime due = _timeProvider.GetUtcNow().UtcDateTime + IngestionRetry.WaitForExtractor;
      return await _jobs.DeferAsync(job.Id, worker, due, ct) ? StageOutcome.Deferred : StageOutcome.LeaseLost;
    }

    List<SourceFileMetadata> rows = entries
      .Select((entry, ordinal) => SourceFileMetadata.Create(file.Id, ordinal, entry.Key, entry.Value))
      .ToList();

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.ReplaceMetadataAsync(file.Id, rows, ct);
      // Replaced even when empty, so a retried stage never keeps the texts of an earlier attempt.
      await _sourceFiles.ReplacePageTextsAsync(pagesFile.Id, pageTexts, ct);
      string detail = ExtractDetail(readsPageTexts, pageTexts, pagesFile.PageCount);
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Extract, detail, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  private async Task<IReadOnlyList<MetadataEntry>> ExtractMetadataAsync(Stream content, SourceFile file, CancellationToken ct)
  {
    IReadOnlyList<MetadataEntry> extracted;
    try
    {
      extracted = await _extractor.ExtractAsync(content, file.FileName, file.ContentType, ct);
    }
    catch (Exception ex) when (!IsRetryable(ex))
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

  private async Task<List<PageText>> ExtractPageTextsAsync(Stream pdf, SourceFile pagesFile, CancellationToken ct)
  {
    IReadOnlyList<string>? texts;
    try
    {
      texts = await _pageTextExtractor.ExtractPageTextsAsync(pdf, ct);
    }
    catch (Exception ex) when (!IsRetryable(ex))
    {
      LogPageTextExtractionFailed(_logger, ex, pagesFile.Id.Value);
      return [];
    }

    if (texts is null)
    {
      LogPageTextsUnreadable(_logger, pagesFile.Id.Value);
      return [];
    }

    if (texts.Count != pagesFile.PageCount)
    {
      LogPageCountMismatch(_logger, pagesFile.Id.Value, texts.Count, pagesFile.PageCount);
      return [];
    }

    return texts.Select((text, sourceIndex) => PageText.Create(pagesFile.Id, sourceIndex, text, PageTextSource.TextLayer)).ToList();
  }

  // The extractor is down, failed (5xx) or timed out: trying again later may work, so the stage fails and is retried. A busy
  // one passes through too, and RunAsync gives the job back.
  private static bool IsRetryable(Exception ex) =>
    ex is OperationCanceledException or HttpRequestException or TimeoutRejectedException or ExtractorBusyException;

  [LoggerMessage(Level = LogLevel.Warning, Message = "The extractor is busy; source file {SourceFileId} waits {Delay} before it is tried again")]
  private static partial void LogExtractorBusy(ILogger logger, Exception exception, Guid sourceFileId, TimeSpan delay);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not extract the metadata of source file {SourceFileId}; it is stored without metadata")]
  private static partial void LogMetadataExtractionFailed(ILogger logger, Exception exception, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped {DroppedCount} metadata pairs of source file {SourceFileId} over the limit of {MaxPairs}")]
  private static partial void LogMetadataPairsDropped(ILogger logger, int droppedCount, Guid sourceFileId, int maxPairs);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not extract the page texts of source file {SourceFileId}; it is stored without page texts")]
  private static partial void LogPageTextExtractionFailed(ILogger logger, Exception exception, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Information, Message = "The extractor could not read the page texts of source file {SourceFileId}; it is stored without page texts")]
  private static partial void LogPageTextsUnreadable(ILogger logger, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The extractor found {TextCount} pages in source file {SourceFileId}, which has {PageCount}; it is stored without page texts")]
  private static partial void LogPageCountMismatch(ILogger logger, Guid sourceFileId, int textCount, int? pageCount);

  // The timeline's note: how many pages of a PDF had a text layer worth keeping.
  private string ExtractDetail(bool readsPageTexts, List<PageText> pageTexts, int? pageCount)
  {
    if (!readsPageTexts)
    {
      return "Metadata read";
    }

    int withText = pageTexts.Count(t => t.Text.Length >= _options.Ocr.MinTextLayerChars);
    if (withText == 0)
    {
      return "No text layer";
    }

    return pageCount is { } total
      ? string.Create(CultureInfo.InvariantCulture, $"Text layer on {withText} of {total} pages")
      : string.Create(CultureInfo.InvariantCulture, $"Text layer on {withText} pages");
  }
}