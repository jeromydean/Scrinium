using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Renders missing renditions on request (RENDER-1). Claims every due request of one source file,
/// renders just those pages and kinds through the splitter (the same child process as at upload),
/// stores them under their <see cref="RenditionKeys"/> (a page PDF with the OCR text layer of the page's stored words,
/// VIEW-2) and deletes the requests. A failure is retried
/// with the ingestion backoff (<see cref="IngestionRetry"/>) until <see cref="ProcessingOptions.MaxAttempts"/>;
/// a file that can't be rendered, or isn't there, fails the requests at once. A failed request keeps
/// <see cref="RenditionRequest.FailedAt"/>, so the API reports the rendition as not available.
/// </summary>
public sealed partial class RenditionRequestProcessor
{
  private readonly IRenditionRequestRepository _requests;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IStorageService _storage;
  private readonly IDocumentSplitter _splitter;
  private readonly IOcrTextLayerWriter _layerWriter;
  private readonly TimeProvider _timeProvider;
  private readonly ProcessingOptions _options;
  private readonly ILogger<RenditionRequestProcessor> _logger;

  /// <summary>Creates the processor.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public RenditionRequestProcessor(
    IRenditionRequestRepository requests,
    ISourceFileRepository sourceFiles,
    IStorageService storage,
    IDocumentSplitter splitter,
    IOcrTextLayerWriter layerWriter,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options,
    ILogger<RenditionRequestProcessor> logger)
  {
    ArgumentNullException.ThrowIfNull(requests);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(layerWriter);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _requests = requests;
    _sourceFiles = sourceFiles;
    _storage = storage;
    _splitter = splitter;
    _layerWriter = layerWriter;
    _timeProvider = timeProvider;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Claims the requests of the next source file, if any, and renders them.</summary>
  /// <returns><c>true</c> when requests were claimed, so the caller should look again at once.</returns>
  public async Task<bool> ProcessNextAsync(string worker, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    IReadOnlyList<RenditionRequest> claimed = await _requests.ClaimAsync(worker, _options.LeaseDuration, ct);
    if (claimed.Count == 0)
    {
      return false;
    }

    RenditionRequest first = claimed[0];
    try
    {
      int stored = await RenderAsync(claimed, ct);
      await _requests.CompleteAsync(first.SourceFileId, worker, ct);
      LogRendered(_logger, stored, first.SourceFileId.Value);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Shutting down: the lease runs out and a worker renders them again.
      throw;
    }
    catch (IngestionRejectedException ex)
    {
      await _requests.FailAsync(first.SourceFileId, worker, Describe(ex), ct);
      LogFailed(_logger, ex, first.SourceFileId.Value, Describe(ex));
    }
    catch (Exception ex)
    {
      int failedAttempts = claimed.Max(r => r.Attempts) + 1;
      if (IngestionRetry.IsExhausted(failedAttempts, _options.MaxAttempts))
      {
        await _requests.FailAsync(first.SourceFileId, worker, Describe(ex), ct);
        LogFailed(_logger, ex, first.SourceFileId.Value, Describe(ex));
      }
      else
      {
        TimeSpan delay = IngestionRetry.DelayAfter(failedAttempts);
        await _requests.RetryLaterAsync(first.SourceFileId, worker, Describe(ex), _timeProvider.GetUtcNow().UtcDateTime + delay, ct);
        LogRetry(_logger, ex, first.SourceFileId.Value, failedAttempts, delay);
      }
    }

    return true;
  }

  // Renders the union of the requested pages and kinds in one call, then stores only what was asked for.
  private async Task<int> RenderAsync(IReadOnlyList<RenditionRequest> claimed, CancellationToken ct)
  {
    SourceFile file = await _sourceFiles.GetByIdAsync(claimed[0].SourceFileId, ct)
      ?? throw new IngestionRejectedException("The source file no longer exists.");
    if (file.Status != SourceFileStatus.Ready)
    {
      throw new IngestionRejectedException("The source file is not ready.");
    }

    RenderRequest request = new(claimed.Select(r => r.SourceIndex).ToList(), claimed.Select(r => r.Kind).ToList());
    int stored = 0;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
    using (RenderedPages rendered = await _splitter.RenderAsync(content, file.FileName, request, ct))
    {
      Dictionary<int, PageRenditions> pages = rendered.Pages.ToDictionary(p => p.SourceIndex);
      foreach (RenditionRequest wanted in claimed)
      {
        if (pages.TryGetValue(wanted.SourceIndex, out PageRenditions? page) && await PutAsync(file, page, wanted.Kind, ct))
        {
          stored++;
        }
        else
        {
          throw new IngestionRejectedException($"Page {wanted.SourceIndex + 1} has no {wanted.Kind} rendition; the file has {rendered.PageCount} page(s).");
        }
      }
    }

    return stored;
  }

  // A page PDF gets the OCR text layer of the page's stored words (VIEW-2); other kinds are stored as rendered.
  private Task<bool> PutAsync(SourceFile file, PageRenditions page, RenditionKind kind, CancellationToken ct) =>
    kind == RenditionKind.Page
      ? OcrLayeredPages.PutRenderedPageAsync(_storage, _layerWriter, file.Id, page, _logger, ct)
      : RenditionStore.PutAsync(_storage, file.Id, page, kind, ct);

  private static string Describe(Exception exception) => exception.GetType().Name + ": " + exception.Message;

  [LoggerMessage(Level = LogLevel.Information, Message = "Rendered {Count} requested rendition(s) of source file {SourceFileId}")]
  private static partial void LogRendered(ILogger logger, int count, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering requested renditions of source file {SourceFileId} failed attempt {Attempt}; trying again in {Delay}")]
  private static partial void LogRetry(ILogger logger, Exception exception, Guid sourceFileId, int attempt, TimeSpan delay);

  [LoggerMessage(Level = LogLevel.Error, Message = "Requested renditions of source file {SourceFileId} failed for good: {Error}")]
  private static partial void LogFailed(ILogger logger, Exception exception, Guid sourceFileId, string error);
}