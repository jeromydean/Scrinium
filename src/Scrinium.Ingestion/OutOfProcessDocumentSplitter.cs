using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion;

/// <summary>
/// Renders in a separate, time-limited process (F1): writes the source file and a request into a new
/// temporary directory, runs the processing worker's <c>render</c> command there through
/// <see cref="IRenderProcessRunner"/>, kills it after <see cref="RenderProcessOptions.Timeout"/>, and
/// returns the files its manifest lists. A crash or hang in PDFium ends only the child. Exit code 3 is a
/// rejection (<see cref="IngestionRejectedException"/>, not retried); any other failure throws
/// <see cref="RenderFailedException"/>, so the stage is retried. The directory is deleted when the
/// returned <see cref="RenderedPages"/> is disposed.
/// </summary>
/// <remarks>
/// It also makes the straightened copies OCR reads (ING-10), because that renders an untrusted page with PDFium too.
/// Such a copy is an extra: when it can't be made, that is logged and the page keeps what OCR read without it.
/// It reads barcodes (ING-8) the same way, with ZXingCpp on the rendered page.
/// </remarks>
public sealed partial class OutOfProcessDocumentSplitter : IDocumentSplitter, IPageStraightener, IPageBarcodeReader
{
  /// <summary>The source file's name in the work directory.</summary>
  public const string SourceFileName = "source";

  /// <summary>The request file's name in the work directory.</summary>
  public const string RequestFileName = "request.json";

  /// <summary>The output directory's name in the work directory.</summary>
  public const string OutputDirectoryName = "out";

  private readonly IRenderProcessRunner _runner;
  private readonly RenderProcessOptions _options;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<OutOfProcessDocumentSplitter> _logger;

  /// <summary>Creates the splitter.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public OutOfProcessDocumentSplitter(
    IRenderProcessRunner runner,
    IOptions<RenderProcessOptions> options,
    TimeProvider timeProvider,
    ILogger<OutOfProcessDocumentSplitter> logger)
  {
    ArgumentNullException.ThrowIfNull(runner);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _runner = runner;
    _options = options.Value;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <inheritdoc />
  public async Task<RenderedPages> RenderAsync(Stream fileStream, string fileName, RenderRequest request, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentNullException.ThrowIfNull(fileName);
    ArgumentNullException.ThrowIfNull(request);

    TemporaryDirectory work = TemporaryDirectory.Create(_logger);
    try
    {
      (RenderManifest manifest, string outputDirectory) = await RunJobAsync(work, fileStream, fileName, path => RenderJob.For(path, fileName, request), ct);
      return Rendered(manifest, outputDirectory, work);
    }
    catch
    {
      work.Dispose();
      throw;
    }
  }

  /// <inheritdoc />
  public async Task<StraightenedPage?> StraightenAsync(Stream page, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(page);

    using (TemporaryDirectory work = TemporaryDirectory.Create(_logger))
    {
      try
      {
        (RenderManifest manifest, string outputDirectory) = await RunJobAsync(work, page, "page.pdf", RenderJob.ForStraightening, ct);
        if (manifest.Straightened is not StraightenedPageFile copy)
        {
          return null;
        }

        if (!double.IsFinite(copy.SkewDegrees) || copy.ImageWidth < 1 || copy.ImageHeight < 1 || copy.PageWidth < 1 || copy.PageHeight < 1)
        {
          throw new RenderFailedException("The renderer's manifest has a straightened page without a size.");
        }

        byte[] pdf = await File.ReadAllBytesAsync(OutputPath(outputDirectory, copy.File), ct);
        return new StraightenedPage(pdf, copy.SkewDegrees, copy.ImageWidth, copy.ImageHeight, copy.PageWidth, copy.PageHeight);
      }
      catch (Exception ex) when (ex is RenderFailedException or IngestionRejectedException)
      {
        LogStraightenFailed(_logger, ex);
        return null;
      }
    }
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<FoundBarcode>?> ReadAsync(Stream source, IReadOnlyList<int> sourceIndexes, IReadOnlyCollection<BarcodeType> types, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(sourceIndexes);
    ArgumentNullException.ThrowIfNull(types);
    if (sourceIndexes.Count == 0 || types.Count == 0)
    {
      return [];
    }

    using (TemporaryDirectory work = TemporaryDirectory.Create(_logger))
    {
      try
      {
        (RenderManifest manifest, _) = await RunJobAsync(work, source, "barcodes", path => RenderJob.ForBarcodes(path, sourceIndexes, types), ct);
        IReadOnlyList<RenderedBarcode> barcodes = manifest.Barcodes ?? throw new RenderFailedException("The renderer's manifest has no barcode list.");

        // No value in the message: it may hold a person's number.
        return barcodes
          .Select(b => b?.ToFound(sourceIndexes, types) ?? throw new RenderFailedException("The renderer's manifest has a barcode that doesn't fit the request."))
          .ToList();
      }
      catch (Exception ex) when (ex is RenderFailedException or IngestionRejectedException)
      {
        LogBarcodesFailed(_logger, ex, sourceIndexes.Count);
        return null;
      }
    }
  }

  /// <summary><c>true</c> when <paramref name="name"/> is a plain file name, with no directory part, so it can only name a file in the output directory.</summary>
  public static bool IsPlainFileName(string? name) =>
    !string.IsNullOrWhiteSpace(name)
    && name == Path.GetFileName(name)
    && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
    && name is not ("." or "..");

  // Writes the source and the job into the work directory, runs the child, and returns the manifest of a job that succeeded.
  private async Task<(RenderManifest Manifest, string OutputDirectory)> RunJobAsync(
    TemporaryDirectory work,
    Stream content,
    string fileName,
    Func<string, RenderJob> createJob,
    CancellationToken ct)
  {
    string sourcePath = Path.Combine(work.Path, SourceFileName);
    using (FileStream source = new(sourcePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
    {
      await content.CopyToAsync(source, ct);
    }

    string requestPath = Path.Combine(work.Path, RequestFileName);
    await File.WriteAllTextAsync(requestPath, createJob(sourcePath).ToJson(), ct);
    string outputDirectory = Directory.CreateDirectory(Path.Combine(work.Path, OutputDirectoryName)).FullName;

    RenderProcessResult result = await RunAsync(requestPath, outputDirectory, ct);
    switch (result.ExitCode)
    {
      case RenderExitCodes.Rendered:
        return (ReadManifest(outputDirectory), outputDirectory);
      case RenderExitCodes.Rejected:
        throw new IngestionRejectedException(ReadManifest(outputDirectory).Reason ?? RenderLimits.DamagedPdfMessage);
      default:
        LogRenderFailed(_logger, fileName, result.ExitCode, result.StandardError);
        throw new RenderFailedException(string.Format(
          CultureInfo.InvariantCulture,
          "The renderer exited with code {0}: {1}",
          result.ExitCode,
          Tail(result.StandardError)));
    }
  }

  private async Task<RenderProcessResult> RunAsync(string requestPath, string outputDirectory, CancellationToken ct)
  {
    using (CancellationTokenSource timeout = new(_options.Timeout, _timeProvider))
    using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token))
    {
      try
      {
        return await _runner.RunAsync(requestPath, outputDirectory, linked.Token);
      }
      catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
      {
        LogRenderTimedOut(_logger, _options.Timeout);
        throw new RenderFailedException($"The renderer took longer than {_options.Timeout} and was stopped.", ex);
      }
    }
  }

  private static RenderManifest ReadManifest(string outputDirectory)
  {
    try
    {
      return RenderManifest.FromJson(File.ReadAllText(Path.Combine(outputDirectory, RenderManifest.FileName)));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
    {
      throw new RenderFailedException("The renderer's manifest can't be read: " + ex.Message, ex);
    }
  }

  // The child reads untrusted files, so its manifest is checked: only plain names of files it wrote are opened.
  private static RenderedPages Rendered(RenderManifest manifest, string outputDirectory, TemporaryDirectory work)
  {
    if (manifest.Status != RenderManifest.Rendered)
    {
      throw new RenderFailedException("The renderer exited with success but its manifest says " + manifest.Status + ".");
    }

    List<PageRenditions> pages = new(manifest.Pages.Count);
    foreach (RenderedPageFiles files in manifest.Pages)
    {
      pages.Add(new PageRenditions(
        files.SourceIndex,
        RenderLimits.ImageExtension,
        OpenerFor(outputDirectory, files.Thumbnail),
        OpenerFor(outputDirectory, files.Page),
        OpenerFor(outputDirectory, files.Preview)));
    }

    try
    {
      return new RenderedPages(manifest.PageCount, pages, work);
    }
    catch (ArgumentException ex)
    {
      throw new RenderFailedException("The renderer's manifest lists pages that don't fit the file: " + ex.Message, ex);
    }
  }

  private static Func<CancellationToken, Task<Stream>>? OpenerFor(string outputDirectory, string? name)
  {
    if (name is null)
    {
      return null;
    }

    string path = OutputPath(outputDirectory, name);
    return _ => Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous));
  }

  private static string OutputPath(string outputDirectory, string? name)
  {
    if (!IsPlainFileName(name) || name is null || !File.Exists(Path.Combine(outputDirectory, name)))
    {
      throw new RenderFailedException("The renderer's manifest names a file it did not write: " + name);
    }

    return Path.Combine(outputDirectory, name);
  }

  private static string Tail(string text)
  {
    const int MaxLength = 500;
    string trimmed = text.Trim();
    return trimmed.Length > MaxLength ? trimmed[^MaxLength..] : trimmed;
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering {FileName} failed with exit code {ExitCode}: {Error}")]
  private static partial void LogRenderFailed(ILogger logger, string fileName, int exitCode, string error);

  [LoggerMessage(Level = LogLevel.Warning, Message = "A page could not be straightened for OCR; it keeps what OCR read without that")]
  private static partial void LogStraightenFailed(ILogger logger, Exception exception);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The barcodes on {PageCount} pages could not be read")]
  private static partial void LogBarcodesFailed(ILogger logger, Exception exception, int pageCount);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The renderer took longer than {Timeout}; it was killed")]
  private static partial void LogRenderTimedOut(ILogger logger, TimeSpan timeout);
}