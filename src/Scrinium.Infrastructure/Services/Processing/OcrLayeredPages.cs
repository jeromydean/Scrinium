using Microsoft.Extensions.Logging;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Keeps OCR'd pages' word boxes and puts their invisible text layer into every page PDF written for them (VIEW-2).
/// Page PDFs are a cache (a missing one is rendered again from the original), so the words are stored on their own
/// (<see cref="OcrWordsKeys"/>) and every path that writes the page PDF of a page with words goes through here.
/// </summary>
internal static partial class OcrLayeredPages
{
  /// <summary>
  /// Stores <paramref name="page"/>'s words, then the page PDF with their text layer under the page's rendition key.
  /// Both writes replace what is there, so a retry writes them again harmlessly.
  /// </summary>
  public static async Task PutOcrAsync(
    IStorageService storage,
    IOcrTextLayerWriter writer,
    Identity sourceFileId,
    int sourceIndex,
    byte[] pagePdf,
    OcrPage page,
    ILogger logger,
    CancellationToken ct)
  {
    using (MemoryStream words = new(OcrWordsJson.Serialize(page)))
    {
      await storage.PutBlobAsync(OcrWordsKeys.For(sourceFileId, sourceIndex), words, OcrWordsJson.ContentType, ct);
    }

    byte[] layered = Apply(writer, sourceFileId, sourceIndex, pagePdf, page, logger);
    if (!ReferenceEquals(layered, pagePdf))
    {
      using (MemoryStream content = new(layered))
      {
        await storage.PutBlobAsync(RenditionKeys.For(sourceFileId, sourceIndex, RenditionKind.Page), content, ContentTypes.Pdf, ct);
      }
    }
  }

  /// <summary>
  /// Stores a freshly rendered page PDF under its rendition key, with the text layer of the page's stored words when
  /// it has some.
  /// </summary>
  /// <returns><c>false</c> when the splitter rendered no page PDF for the page.</returns>
  public static async Task<bool> PutRenderedPageAsync(
    IStorageService storage,
    IOcrTextLayerWriter writer,
    Identity sourceFileId,
    PageRenditions page,
    ILogger logger,
    CancellationToken ct)
  {
    Func<CancellationToken, Task<Stream>>? open = page.OpenerFor(RenditionKind.Page);
    if (open is null)
    {
      return false;
    }

    byte[] pagePdf;
    using (Stream rendered = await open(ct))
    using (MemoryStream copy = new())
    {
      await rendered.CopyToAsync(copy, ct);
      pagePdf = copy.ToArray();
    }

    OcrPage? words = await ReadWordsAsync(storage, sourceFileId, page.SourceIndex, logger, ct);
    byte[] content = words is null ? pagePdf : Apply(writer, sourceFileId, page.SourceIndex, pagePdf, words, logger);
    using (MemoryStream stream = new(content))
    {
      await storage.PutBlobAsync(RenditionKeys.For(sourceFileId, page.SourceIndex, RenditionKind.Page), stream, page.ContentTypeOf(RenditionKind.Page), ct);
    }

    return true;
  }

  /// <summary>Reads a page's stored words; <c>null</c> when it has none (or they can't be read, which is logged).</summary>
  public static async Task<OcrPage?> ReadWordsAsync(IStorageService storage, Identity sourceFileId, int sourceIndex, ILogger logger, CancellationToken ct)
  {
    StoredBlob? blob = await storage.OpenBlobAsync(OcrWordsKeys.For(sourceFileId, sourceIndex), ct);
    if (blob is null)
    {
      return null;
    }

    byte[] stored;
    using (Stream content = blob.Content)
    using (MemoryStream copy = new())
    {
      await content.CopyToAsync(copy, ct);
      stored = copy.ToArray();
    }

    try
    {
      return OcrWordsJson.Deserialize(stored);
    }
    catch (FormatException ex)
    {
      LogWordsUnreadable(logger, ex, sourceIndex + 1, sourceFileId.Value);
      return null;
    }
  }

  // A page PDF the writer can't read keeps no layer: the page text is stored anyway, so search still finds the page.
  private static byte[] Apply(IOcrTextLayerWriter writer, Identity sourceFileId, int sourceIndex, byte[] pagePdf, OcrPage page, ILogger logger)
  {
    try
    {
      return writer.Apply(pagePdf, page);
    }
    catch (ArgumentException ex)
    {
      LogLayerFailed(logger, ex, sourceIndex + 1, sourceFileId.Value);
      return pagePdf;
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "The OCR text layer could not be written into page {PageNumber} of source file {SourceFileId}; the page PDF is stored without it")]
  private static partial void LogLayerFailed(ILogger logger, Exception exception, int pageNumber, Guid sourceFileId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The stored OCR words of page {PageNumber} of source file {SourceFileId} can't be read; the page PDF is stored without its text layer")]
  private static partial void LogWordsUnreadable(ILogger logger, Exception exception, int pageNumber, Guid sourceFileId);
}