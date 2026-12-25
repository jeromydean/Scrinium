using System.Globalization;
using System.Runtime.ExceptionServices;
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
/// the text layer (<see cref="OcrPagePlanner.Choose"/>). For a page whose OCR text wins, it keeps the word boxes and
/// writes them into the page PDF as an invisible text layer (VIEW-2, <see cref="OcrLayeredPages"/>), before the sheets
/// are attached, so no sheet is ever visible without its layer. A page OCR read poorly
/// (<see cref="OcrReadQuality.NeedsStraightening"/>: tilted, faint or shadowed) is read a second time from a
/// straightened copy (<see cref="IPageStraightener"/>, ING-10), and the better read is kept. Then it marks the file ready, together with its PDF
/// conversion if it has one, so a job reusing the file attaches its sheets only once their text exists.
/// </summary>
/// <remarks>
/// <para>
/// Several pages are read at once (ING-12), each in a slot of the <see cref="OcrGate"/> all jobs of the process share.
/// Only pages overlap: a page's own steps keep their order, and only the stage's own flow uses the database, because
/// <see cref="ScriniumDbContext"/> isn't thread-safe.
/// </para>
/// <para>
/// Pages are committed in batches of <see cref="OcrOptions.BatchDurationFor"/>, each with a lease renewal, so a
/// long scan never outlives its lease; the lease is renewed on that schedule even when no page has finished. A stage that
/// fails or stops after a batch starts again where it stopped: pages already read by OCR are never planned again. When a
/// page fails, no more are started, the running ones finish, and what was read is committed before the stage fails.
/// </para>
/// <para>
/// A page OCR can't read (<c>null</c>, or an <see cref="ExtractionFailedException"/>) is stored as <c>""</c> from
/// OCR, so the upload succeeds and the page is not tried again. When OCR is down or times out
/// (<see cref="HttpRequestException"/>, <see cref="TimeoutRejectedException"/>), the stage fails and the pipeline
/// retries it. When OCR stays busy (<see cref="ExtractorBusyException"/>, also on a second read), the job is given back for
/// <see cref="IngestionRetry.WaitForExtractor"/> without using an attempt (ISSUE-18). A second read that OCR answers with
/// an error, or that times out, only loses the second read. The pages of a PDF conversion of an Office or text file are
/// not read by OCR (out of scope for ING-3).
/// </para>
/// </remarks>
public sealed partial class OcrStage
{
  // The shortest time between two lease renewals while no page finishes.
  private static readonly TimeSpan MinRenewal = TimeSpan.FromSeconds(1);

  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IPageOcr _ocr;
  private readonly IPageStraightener _straightener;
  private readonly IDocumentSplitter _splitter;
  private readonly IOcrTextLayerWriter _layerWriter;
  private readonly OcrGate _gate;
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
    IPageStraightener straightener,
    IDocumentSplitter splitter,
    IOcrTextLayerWriter layerWriter,
    OcrGate gate,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options,
    ILogger<OcrStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(ocr);
    ArgumentNullException.ThrowIfNull(straightener);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(layerWriter);
    ArgumentNullException.ThrowIfNull(gate);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _ocr = ocr;
    _straightener = straightener;
    _splitter = splitter;
    _layerWriter = layerWriter;
    _gate = gate;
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
    int recognized = 0;
    int straightened = 0;
    if (ReferenceEquals(pagesFile, file))
    {
      IReadOnlyList<PageText> stored = await _sourceFiles.GetPageTextsAsync(pagesFile.Id, ct);
      IReadOnlyList<int> pages = OcrPagePlanner.PagesToRecognize(pageCount, stored, _options.Ocr.MinTextLayerChars);
      Dictionary<int, PageText> textLayers = stored.Where(t => t.Source == PageTextSource.TextLayer).ToDictionary(t => t.SourceIndex);
      StageOutcome? stopped = await ReadPagesAsync(job, worker, pagesFile, pages, textLayers, batch, page =>
      {
        recognized++;
        straightened += page.Straightened ? 1 : 0;
      }, ct);
      if (stopped is { } outcome)
      {
        return outcome;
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

      string detail = recognized == 0
        ? "No pages needed OCR"
        : string.Create(CultureInfo.InvariantCulture, $"Read {recognized} {(recognized == 1 ? "page" : "pages")} by OCR{(straightened == 0 ? string.Empty : ", " + straightened.ToString(CultureInfo.InvariantCulture) + " straightened")}");
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Ocr, detail, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  // Reads the pages, several at once, and leaves those of the last batch in batch. Returns null when every page was read, or
  // how the stage ends early; throws a page's failure, after committing the pages that were read.
  private async Task<StageOutcome?> ReadPagesAsync(
    IngestionJob job,
    string worker,
    SourceFile pagesFile,
    IReadOnlyList<int> pages,
    Dictionary<int, PageText> textLayers,
    List<PageText> batch,
    Action<PageRead> onRead,
    CancellationToken ct)
  {
    TimeSpan batchDuration = _options.Ocr.BatchDurationFor(_options.LeaseDuration);
    // While pages run, the lease is renewed on the same schedule, but never in a tight loop.
    TimeSpan renewEvery = batchDuration > MinRenewal ? batchDuration : MinRenewal;
    DateTimeOffset batchStart = _timeProvider.GetUtcNow();
    List<Task<PageRead?>> running = [];
    Exception? failure = null;
    int next = 0;
    int done = 0;

    using (CancellationTokenSource cancelRunning = CancellationTokenSource.CreateLinkedTokenSource(ct))
    using (CancellationTokenSource stopQueued = CancellationTokenSource.CreateLinkedTokenSource(cancelRunning.Token))
    {
      try
      {
        while (true)
        {
          // A finished page is handled before another starts, so a failure stops the rest as early as possible.
          while (!stopQueued.IsCancellationRequested && next < pages.Count && running.Count < _gate.Limit && !running.Exists(p => p.IsCompleted))
          {
            int sourceIndex = pages[next++];
            running.Add(ReadPageInSlotAsync(pagesFile, sourceIndex, textLayers.GetValueOrDefault(sourceIndex), stopQueued, cancelRunning.Token));
          }

          if (running.Count == 0)
          {
            break;
          }

          Task<PageRead?>? finished = await WaitForPageAsync(running, batchStart + renewEvery, ct);
          if (finished is not null)
          {
            running.Remove(finished);
            PageRead? page;
            try
            {
              page = await finished;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
              throw;
            }
            catch (Exception ex)
            {
              LogPageStoppedStage(_logger, ex, pagesFile.Id.Value);
              // A real failure wins over a busy OCR: it must count as an attempt, or the job could wait for ever.
              if (failure is null || (failure is ExtractorBusyException && ex is not ExtractorBusyException))
              {
                failure = ex;
              }

              continue;
            }

            if (page is null)
            {
              // Dropped because another page failed; that page's exception ends the stage.
              continue;
            }

            batch.Add(page.Text);
            onRead(page);
            done++;

            // Every page, so the upload's progress moves while OCR runs (API-2).
            if (!await _jobs.ReportProgressAsync(job.Id, worker, done, pages.Count, ct))
            {
              return StageOutcome.LeaseLost;
            }
          }

          bool morePages = running.Count > 0 || (!stopQueued.IsCancellationRequested && next < pages.Count);
          bool due = finished is null || _timeProvider.GetUtcNow() - batchStart >= batchDuration;
          if (morePages && due)
          {
            if (!await CommitBatchAsync(job, worker, pagesFile, batch, pages.Count - done, ct))
            {
              return StageOutcome.LeaseLost;
            }

            batchStart = _timeProvider.GetUtcNow();
          }
        }
      }
      finally
      {
        // Pages still run only when the lease was lost, the worker stops or the database failed: none may outlive the stage.
        await cancelRunning.CancelAsync();
        await ((Task)Task.WhenAll(running)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
      }
    }

    if (failure is null)
    {
      return null;
    }

    if (batch.Count > 0 && !await CommitBatchAsync(job, worker, pagesFile, batch, pages.Count - done, ct))
    {
      return StageOutcome.LeaseLost;
    }

    if (failure is ExtractorBusyException)
    {
      LogOcrBusy(_logger, pagesFile.Id.Value, IngestionRetry.WaitForExtractor);
      DateTime dueAt = _timeProvider.GetUtcNow().UtcDateTime + IngestionRetry.WaitForExtractor;
      return await _jobs.DeferAsync(job.Id, worker, dueAt, ct) ? StageOutcome.Deferred : StageOutcome.LeaseLost;
    }

    ExceptionDispatchInfo.Throw(failure);
    return null;
  }

  // The first page that has finished, or null when the lease must be renewed before one does.
  private async Task<Task<PageRead?>?> WaitForPageAsync(List<Task<PageRead?>> running, DateTimeOffset renewAt, CancellationToken ct)
  {
    Task<PageRead?>? finished = running.Find(p => p.IsCompleted);
    TimeSpan left = renewAt - _timeProvider.GetUtcNow();
    if (finished is not null || left <= TimeSpan.Zero)
    {
      return finished;
    }

    using (CancellationTokenSource stopTimer = CancellationTokenSource.CreateLinkedTokenSource(ct))
    {
      Task timer = Task.Delay(left, _timeProvider, stopTimer.Token);
      await Task.WhenAny([.. running, timer]);
      ct.ThrowIfCancellationRequested();
      await stopTimer.CancelAsync();
      return running.Find(p => p.IsCompleted);
    }
  }

  // One page in a slot of the gate. When it fails, the job's pages that still wait for a slot are dropped before this one's
  // is free, so none of them starts; a dropped page returns null.
  private async Task<PageRead?> ReadPageInSlotAsync(SourceFile pagesFile, int sourceIndex, PageText? textLayer, CancellationTokenSource stopQueued, CancellationToken ct)
  {
    IDisposable slot;
    try
    {
      slot = await _gate.EnterAsync(stopQueued.Token);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      return null;
    }

    using (slot)
    {
      // The slot can be granted at the moment the wait is cancelled.
      if (stopQueued.IsCancellationRequested)
      {
        ct.ThrowIfCancellationRequested();
        return null;
      }

      try
      {
        return await ReadAndStorePageAsync(pagesFile, sourceIndex, textLayer, ct);
      }
      catch
      {
        await stopQueued.CancelAsync();
        throw;
      }
    }
  }

  // One page, from its stored PDF to its text layer. No database here: pages run at the same time.
  private async Task<PageRead> ReadAndStorePageAsync(SourceFile pagesFile, int sourceIndex, PageText? textLayer, CancellationToken ct)
  {
    (byte[] pagePdf, OcrPage? ocrPage) = await RecognizeAsync(pagesFile, sourceIndex, ct);
    PageText chosen = OcrPagePlanner.Choose(pagesFile.Id, sourceIndex, textLayer, ocrPage?.Text ?? string.Empty);
    if (chosen.Source != PageTextSource.Ocr || ocrPage is null || ocrPage.Lines.Count == 0)
    {
      return new PageRead(chosen, Straightened: false);
    }

    // Before the batch's commit, so a page stored as read always has its words and layer; a retry writes them again.
    await OcrLayeredPages.PutOcrAsync(_storage, _layerWriter, pagesFile.Id, sourceIndex, pagePdf, ocrPage, _logger, ct);
    return new PageRead(chosen, ocrPage.SkewDegrees != 0);
  }

  // Stores and clears the pages read so far (there may be none) and renews the lease, staying at this stage; false when the lease was lost.
  private async Task<bool> CommitBatchAsync(IngestionJob job, string worker, SourceFile pagesFile, List<PageText> batch, int remaining, CancellationToken ct)
  {
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.UpsertPageTextsAsync(pagesFile.Id, batch, ct);
      if (!await _jobs.RenewLeaseAsync(job.Id, worker, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return false;
      }

      await transaction.CommitAsync(ct);
    }

    if (batch.Count > 0)
    {
      LogBatchCommitted(_logger, batch.Count, pagesFile.Id.Value, remaining);
      batch.Clear();
    }

    return true;
  }

  // The page PDF that was read, and what OCR found on it (null when OCR couldn't read it).
  private async Task<(byte[] PagePdf, OcrPage? Page)> RecognizeAsync(SourceFile pagesFile, int sourceIndex, CancellationToken ct)
  {
    byte[] pagePdf = await ReadPageAsync(pagesFile, sourceIndex, ct);
    OcrPage? page;
    using (MemoryStream input = new(pagePdf, writable: false))
    {
      try
      {
        page = await _ocr.RecognizeAsync(input, ct);
      }
      catch (ExtractionFailedException ex)
      {
        LogPageOcrFailed(_logger, ex, sourceIndex + 1, pagesFile.Id.Value);
        page = null;
      }
    }

    if (OcrReadQuality.NeedsStraightening(page)
      && await RecognizeStraightenedAsync(pagePdf, pagesFile, sourceIndex, ct) is OcrPage straightened
      && OcrReadQuality.PrefersStraightened(page, straightened))
    {
      LogPageStraightened(_logger, sourceIndex + 1, pagesFile.Id.Value, straightened.SkewDegrees);
      return (pagePdf, straightened);
    }

    if (page is null)
    {
      LogPageUnreadable(_logger, sourceIndex + 1, pagesFile.Id.Value);
    }

    return (pagePdf, page);
  }

  // The page read from its straightened copy; null when there is no copy or OCR can't read it. The first read already
  // succeeded, so an error OCR answers with, or a timeout, must not fail the upload; an unreachable OCR still retries the stage.
  private async Task<OcrPage?> RecognizeStraightenedAsync(byte[] pagePdf, SourceFile pagesFile, int sourceIndex, CancellationToken ct)
  {
    StraightenedPage? copy;
    using (MemoryStream input = new(pagePdf, writable: false))
    {
      copy = await _straightener.StraightenAsync(input, ct);
    }

    if (copy is null)
    {
      return null;
    }

    using (MemoryStream input = new(copy.Pdf, writable: false))
    {
      try
      {
        OcrPage? read = await _ocr.RecognizeAsync(input, ct);
        return read is null ? null : copy.PlaceOnPage(read);
      }
      catch (Exception ex) when (ex is ExtractionFailedException or TimeoutRejectedException or HttpRequestException { StatusCode: not null })
      {
        LogStraightenedOcrFailed(_logger, ex, sourceIndex + 1, pagesFile.Id.Value);
        return null;
      }
    }
  }

  // Renditions are a cache: a missing page PDF is rendered again (and stored again, with its OCR layer if the page has
  // stored words) from the file.
  private async Task<byte[]> ReadPageAsync(SourceFile pagesFile, int sourceIndex, CancellationToken ct)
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
        if (page is null || !await OcrLayeredPages.PutRenderedPageAsync(_storage, _layerWriter, pagesFile.Id, page, _logger, ct))
        {
          throw new IngestionRejectedException($"Page {sourceIndex + 1} could not be rendered; the file has {rendered.PageCount} page(s).");
        }
      }

      blob = await _storage.OpenBlobAsync(key, ct)
        ?? throw new InvalidOperationException($"The page PDF {key} is missing right after it was stored.");
    }

    using (Stream content = blob.Content)
    using (MemoryStream copy = new())
    {
      await content.CopyToAsync(copy, ct);
      return copy.ToArray();
    }
  }

  // What the stage keeps of a page it read: its text, and whether that comes from a straightened copy.
  private sealed record PageRead(PageText Text, bool Straightened);

  [LoggerMessage(Level = LogLevel.Warning, Message = "A page of source file {SourceFileId} could not be read by OCR now; no more pages are started")]
  private static partial void LogPageStoppedStage(ILogger logger, Exception exception, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR is busy; source file {SourceFileId} waits {Delay} before its remaining pages are read")]
  private static partial void LogOcrBusy(ILogger logger, Guid sourceFileId, TimeSpan delay);

  [LoggerMessage(Level = LogLevel.Information, Message = "Read {PageCount} page(s) of source file {SourceFileId} by OCR")]
  private static partial void LogPagesRecognized(ILogger logger, int pageCount, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Information, Message = "Stored the OCR text of {PageCount} page(s) of source file {SourceFileId}; {Remaining} page(s) remain")]
  private static partial void LogBatchCommitted(ILogger logger, int pageCount, Guid sourceFileId, int remaining);

  [LoggerMessage(Level = LogLevel.Information, Message = "Page {PageNumber} of source file {SourceFileId} was read from a straightened copy; its text is tilted {SkewDegrees} degrees")]
  private static partial void LogPageStraightened(ILogger logger, int pageNumber, Guid sourceFileId, double skewDegrees);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR of the straightened copy of page {PageNumber} of source file {SourceFileId} failed; the page keeps its first read")]
  private static partial void LogStraightenedOcrFailed(ILogger logger, Exception exception, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR could not read page {PageNumber} of source file {SourceFileId}; it is stored without text")]
  private static partial void LogPageUnreadable(ILogger logger, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "OCR of page {PageNumber} of source file {SourceFileId} failed")]
  private static partial void LogPageOcrFailed(ILogger logger, Exception exception, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Information, Message = "The page PDF of page {PageNumber} of source file {SourceFileId} was missing; rendering it again")]
  private static partial void LogPageRenderedAgain(ILogger logger, int pageNumber, Guid sourceFileId);
}