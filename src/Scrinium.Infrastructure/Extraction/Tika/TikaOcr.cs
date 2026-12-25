using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Xml;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Reads one page by OCR through an Apache Tika server (ING-3): Tesseract, called through the server's
/// <see cref="Preset"/> preset, which answers with hOCR (VIEW-2), so one request gives the page's words, their
/// positions and its text (<see cref="HocrReader"/>). The <see cref="HttpClient.BaseAddress"/> must end with <c>/</c>, e.g.
/// <c>http://localhost:9998/</c> (use <see cref="Http.BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// <para>
/// The OCR settings (OCR only, 300 DPI, <c>eng+deu</c>, hOCR output) live in the preset in <c>docker/tika/tika-config.json</c>; the
/// request carries only the page, so no caller can change them. Tika's other routes keep OCR off. Measured in
/// <c>docs/benchmarks/ING-3.md</c> and <c>docs/benchmarks/VIEW-2.md</c>.
/// </para>
/// <para>
/// Each request is sent once (<see cref="HttpResilience.DisableRetry"/>); the ingestion stage's own retry is enough.
/// Only a 429 (every Tika fork is busy, nothing was parsed) is sent again after its <c>Retry-After</c>; when Tika stays
/// full, <see cref="ExtractorBusyException"/> tells the stage to come back later (ISSUE-18).
/// Answers: a 200 with exactly one page is read; a 422, or a 200 for bytes Tika doesn't read as a PDF, gives
/// <c>null</c>; a 404 means the preset is missing (a deployment error) and throws <see cref="HttpRequestException"/>
/// like a 5xx, so the stage fails visibly instead of storing empty texts; any other 4xx but 429, malformed XML or hOCR, or a page
/// count other than one throws <see cref="ExtractionFailedException"/>.
/// </para>
/// </remarks>
public sealed partial class TikaOcr : IPageOcr
{
  /// <summary>The name of the OCR preset in Tika's server config.</summary>
  public const string Preset = "ocr";

  /// <summary>The route that OCRs a file and returns XHTML (<c>text/xml</c>), relative to the base address.</summary>
  public const string OcrPath = "tika/preset/" + Preset + "/xml";

  private readonly HttpClient _httpClient;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<TikaOcr> _logger;

  public TikaOcr(HttpClient httpClient, TimeProvider timeProvider, ILogger<TikaOcr> logger)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _httpClient = httpClient;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <inheritdoc/>
  /// <exception cref="ExtractionFailedException">
  /// Tika refused the request with a 4xx other than 404, 422 and 429, answered with XML or hOCR that can't be read, or found
  /// other than one page.
  /// </exception>
  /// <exception cref="ExtractorBusyException">Every Tika fork stayed busy (429).</exception>
  /// <exception cref="HttpRequestException">Tika failed (5xx), lacks the preset (404) or couldn't be reached.</exception>
  public async Task<OcrPage?> RecognizeAsync(Stream page, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(page);

    TikaAnswer answer = await TikaRequest.SendAsync(_httpClient, OcrPath, page, new MediaTypeHeaderValue(ContentTypes.Pdf), "text/xml", _timeProvider, ct);
    if (answer.Status == HttpStatusCode.OK)
    {
      return ReadPage(answer.Body);
    }

    int status = (int)answer.Status;
    if (answer.Status == HttpStatusCode.UnprocessableEntity)
    {
      LogUnparseable(_logger, answer.BodyForLog);
      return null;
    }

    string message = string.Create(CultureInfo.InvariantCulture, $"Tika answered {status} to {OcrPath}.");
    if (status is >= 400 and < 500 && answer.Status != HttpStatusCode.NotFound)
    {
      LogRefused(_logger, status, answer.BodyForLog);
      throw new ExtractionFailedException(message);
    }

    LogFailed(_logger, status, answer.BodyForLog);
    throw new HttpRequestException(message, null, answer.Status);
  }

  private OcrPage? ReadPage(string xhtml)
  {
    IReadOnlyList<OcrPage>? pages;
    try
    {
      pages = HocrReader.ReadPdf(xhtml);
    }
    catch (XmlException ex)
    {
      throw new ExtractionFailedException("Tika's OCR answer is not well-formed XML.", ex);
    }
    catch (FormatException ex)
    {
      throw new ExtractionFailedException("Tika's OCR answer has hOCR that can't be read.", ex);
    }

    if (pages is null)
    {
      LogNotPdf(_logger);
      return null;
    }

    if (pages.Count != 1)
    {
      throw new ExtractionFailedException(string.Create(CultureInfo.InvariantCulture, $"Tika's OCR answer has {pages.Count} pages; one was sent."));
    }

    return pages[0];
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika could not parse the page for OCR: {Body}")]
  private static partial void LogUnparseable(ILogger logger, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika did not read the page sent for OCR as a PDF")]
  private static partial void LogNotPdf(ILogger logger);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika refused the OCR request with status {Status}: {Body}")]
  private static partial void LogRefused(ILogger logger, int status, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika failed on the OCR request with status {Status}: {Body}")]
  private static partial void LogFailed(ILogger logger, int status, string body);
}