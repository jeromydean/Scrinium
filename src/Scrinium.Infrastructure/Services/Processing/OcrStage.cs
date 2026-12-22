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
/// The <see cref="IngestionStage.Ocr"/> stage (ING-3): reads by OCR every page of the file whose pages became
/// sheets that has no usable text (<see cref="OcrPagePlanner.PagesToRecognize"/>), sending each page's stored
/// one-page PDF (<see cref="RenditionKind.Page"/>) to <see cref="IPageOcr"/>, and keeps the better of OCR and
/// the text layer (<see cref="OcrPagePlanner.Choose"/>). Then it marks the file ready, together with its PDF
/// conversion if it has one, so a job reusing the file attaches its sheets only once their text exists.
/// </summary>
/// <remarks>
/// <para>
/// Pages are committed in batches of <see cref="OcrOptions.BatchDurationFor"/>, each with a lease renewal, so a
/// long scan never outlives its lease. A stage that fails or stops after a batch starts again where it stopped:
/// pages already read by OCR are never planned again.
/// </para>
/// <para>
/// A page OCR can't read (<c>null</c>, or an <see cref="ExtractionFailedException"/>) is stored as <c>""</c> from
/// OCR, so the upload succeeds and the page is not tried again. When OCR is down or times out
/// (<see cref="HttpRequestException"/>, <see cref="TimeoutRejectedException"/>), the stage fails and the pipeline
/// retries it. The pages of a PDF conversion of an Office or text file are not read by OCR (out of scope for ING-3).
/// </para>
/// </remarks>
public sealed partial class OcrStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IPageOcr _ocr;
  private readonly IDocumentSplitter _splitter;
  private readonly TimeProvider _timeProvider;
  private readonly ProcessingOptions _options;
  private readonly ILogger<OcrStage> _logger;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public OcrStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IPageOcr ocr,
    IDocumentSplitter splitter,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options,
    ILogger<OcrStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(ocr);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _ocr = ocr;
    _splitter = splitter;
    _timeProvider = timeProvider;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing.</exception>
  /// <exception cref="InvalidOperationException">The file has no page count or needs a conversion it does not have (Split did not run).</exception>
  /// <exception cref="HttpRequestException">OCR failed or couldn't be reached; the stage is retried.</exception>
  /// <exception cref="TimeoutRejectedException">OCR timed out; the stage is retried.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");
    SourceFile pagesFile = await PagesFile.GetAsync(_sourceFiles, file, ct);
    int pageCount = pagesFile.PageCount
      ?? throw new InvalidOperationException($"Source file {pagesFile.Id} has no page count at the Ocr stage.");

    List<PageText> batch = [];
    if (ReferenceEquals(pagesFile, file))
    {
      IReadOnlyList<PageText> stored = await _sourceFiles.GetPageTextsAsync(pagesFile.Id, ct);
      IReadOnlyList<int> pages = OcrPagePlanner.PagesToRecognize(pageCount, stored, _options.Ocr.MinTextLayerChars);
      Dictionary<int, PageText> textLayers = stored.Where(t => t.Source == PageTextSource.TextLayer).ToDictionary(t => t.SourceIndex);
      TimeSpan batchDuration = _options.Ocr.BatchDurationFor(_options.LeaseDuration);
      DateTimeOffset batchStart = _timeProvider.GetUtcNow();

      for (int i = 0; i < pages.Count; i++)
      {
        int sourceIndex = pages[i];
        string ocrText = await RecognizeAsync(pagesFile, sourceIndex, ct);
        batch.Add(OcrPagePlanner.Choose(pagesFile.Id, sourceIndex, textLayers.GetValueOrDefault(sourceIndex), ocrText));

        bool morePages = i < pages.Count - 1;
        if (morePages && _timeProvider.GetUtcNow() - batchStart >= batchDuration)
        {
          if (!await CommitBatchAsync(job, worker, pagesFile, batch, ct))
          {
            return StageOutcome.LeaseLost;
          }

          LogBatchCommitted(_logger, batch.Count, pagesFile.Id.Value, pages.Count - i - 1);
          batch.Clear();
          batchStart = _timeProvider.GetUtcNow();
        }
      }

      if (pages.Count > 0)
      {
        LogPagesRecognized(_logger, pages.Count, pagesFile.Id.Value);
      }
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.UpsertPageTextsAsync(pagesFile.Id, batch, ct);
      file.MarkReady();
      await _sourceFiles.UpdateAsync(file, ct);
      if (!ReferenceEquals(pagesFile, file))
      {
        pagesFile.MarkReady();
        await _sourceFiles.UpdateAsync(pagesFile, ct);
      }

      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStages.Next(IngestionStage.Ocr), _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  // Stores the pages read so far and renews the lease, staying at this stage; false when the lease was lost.
  private async Task<bool> CommitBatchAsync(IngestionJob job, string worker, SourceFile pagesFile, List<PageText> batch, CancellationToken ct)
  {
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.UpsertPageTextsAsync(pagesFile.Id, batch, ct);
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Ocr, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return false;
      }

      await transaction.CommitAsync(ct);
      return true;
    }
  }

  private async Task<string> RecognizeAsync(SourceFile pagesFile, int sourceIndex, CancellationToken ct)
  {
    string? text;
    using (MemoryStream page = await ReadPageAsync(pagesFile, sourceIndex, ct))
    {
      try
      {
        text = await _ocr.RecognizeAsync(page, ct);
      }
      catch (ExtractionFailedException ex)
      {
        LogPageOcrFailed(_logger, ex, sourceIndex + 1, pagesFile.Id.Value);
        return string.Empty;
      }
    }

    if (text is null)
    {
      LogPageUnreadable(_logger, sourceIndex + 1, pagesFile.Id.Value);
      return string.Empty;
    }

    return text;
  }

  // Renditions are a cache: a missing page PDF is rendered again (and stored again) from the file.
  private async Task<MemoryStream> ReadPageAsync(SourceFile pagesFile, int sourceIndex, CancellationToken ct)
  {
    string key = RenditionKeys.For(pagesFile.Id, sourceIndex, RenditionKind.Page);
    StoredBlob? blob = await _storage.OpenBlobAsync(key, ct);
    if (blob is null)
    {
      LogPageRenderedAgain(_logger, sourceIndex + 1, pagesFile.Id.Value);
      RenderRequest request = new([sourceIndex], [RenditionKind.Page]);
      using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, pagesFile, ct))
      using (RenderedPages rendered = await _splitter.RenderAsync(content, pagesFile.FileName, request, ct))
      {
        PageRenditions? page = rendered.Pages.FirstOrDefault(p => p.SourceIndex == sourceIndex);
        if (page is null || !await RenditionStore.PutAsync(_storage, pagesFile.Id, page, RenditionKind.Page, ct))
        {
          throw new IngestionRejectedException($"Page {sourceIndex + 1} could not be rendered; the file has {rendered.PageCount} page(s).");
        }
      }

      blob = await _storage.OpenBlobAsync(key, ct)
        ?? throw new InvalidOperationException($"The page PDF {key} is missing right after it was stored.");
    }

    MemoryStream copy = new();
    try
    {
      using (Stream content = blob.Content)
      {
        await content.CopyToAsync(copy, ct);
      }

      copy.Position = 0;
      return copy;
    }
    catch
    {
      await copy.DisposeAsync();
      throw;
    }
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Read {PageCount} page(s) of source file {SourceFileId} by OCR")]
  private static partial void LogPagesRecognized(ILogger logger, int pageCount, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Information, Message = "Stored the OCR text of {PageCount} page(s) of source file {SourceFileId}; {Remaining} page(s) remain")]
  private static partial void LogBatchCommitted(ILogger logger, int pageCount, Guid sourceFileId, int remaining);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR could not read page {PageNumber} of source file {SourceFileId}; it is stored without text")]
  private static partial void LogPageUnreadable(ILogger logger, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR of page {PageNumber} of source file {SourceFileId} failed; it is stored without text")]
  private static partial void LogPageOcrFailed(ILogger logger, Exception exception, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Information, Message = "The page PDF of page {PageNumber} of source file {SourceFileId} was missing; rendering it again")]
  private static partial void LogPageRenderedAgain(ILogger logger, int pageNumber, Guid sourceFileId);
}