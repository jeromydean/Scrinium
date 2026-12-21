using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Conversion.Gotenberg;

/// <summary>
/// Converts Office and text files to PDF through Gotenberg's LibreOffice route. The
/// <see cref="HttpClient.BaseAddress"/> must end with <c>/</c>, e.g. <c>http://localhost:3000/</c>
/// (use <see cref="Http.BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// The request is never retried by the HTTP layer (<see cref="HttpResilience.DisableRetry"/>): the ingestion
/// stage's own retry is the only one, so a hostile file isn't converted up to 20 times. The file is sent as
/// <c>document&lt;extension&gt;</c>, never under the uploader's file name. Gotenberg's answer text is logged, never
/// shown to the uploader. What the answers mean was measured in <c>docs/benchmarks/CONV-1.md</c>.
/// </remarks>
public sealed partial class GotenbergDocumentConverter : IDocumentConverter
{
  /// <summary>The route that converts documents, relative to the base address.</summary>
  public const string ConvertPath = "forms/libreoffice/convert";

  /// <summary>The name of the form part that carries the file.</summary>
  public const string FilePartName = "files";

  /// <summary>The file name the converter sends, without its extension.</summary>
  public const string FileNameStem = "document";

  /// <summary>The response header that names Gotenberg's trace of a request.</summary>
  public const string TraceHeader = "Gotenberg-Trace";

  // What Gotenberg 8.40 says when it opens an encrypted modern Office or ODF file (docs/benchmarks/CONV-1.md).
  private const string PasswordMarker = "password-protected";

  private const int MaxLoggedBodyLength = 500;
  private const int BufferSize = 81920;

  private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

  [GeneratedRegex(@"^\.[a-z0-9]{1,8}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
  private static partial Regex ExtensionPattern();

  private readonly HttpClient _httpClient;
  private readonly ILogger<GotenbergDocumentConverter> _logger;

  public GotenbergDocumentConverter(HttpClient httpClient, ILogger<GotenbergDocumentConverter> logger)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(logger);
    _httpClient = httpClient;
    _logger = logger;
  }

  public async Task<ConvertedDocument> ConvertToPdfAsync(Stream content, string extension, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(content);
    ArgumentNullException.ThrowIfNull(extension);
    if (!ExtensionPattern().IsMatch(extension))
    {
      throw new ArgumentException("The extension must be a dot and up to 8 lowercase letters or digits, e.g. .docx.", nameof(extension));
    }

    using (HttpRequestMessage request = new(HttpMethod.Post, ConvertPath))
    {
      // Not disposed: disposing a StreamContent disposes the caller's stream, and the caller owns it.
      StreamContent file = new(content);
      file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
      MultipartFormDataContent form = new();
      form.Add(file, FilePartName, FileNameStem + extension);
      request.Content = form;
      HttpResilience.DisableRetry(request);

      try
      {
        // Headers only: a large PDF is streamed to a temporary file, never buffered here.
        using (HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
        {
          return await ReadAnswerAsync(response, extension, ct);
        }
      }
      finally
      {
        // Detach the content so disposing the request leaves the caller's stream open.
        request.Content = null;
      }
    }
  }

  private async Task<ConvertedDocument> ReadAnswerAsync(HttpResponseMessage response, string extension, CancellationToken ct)
  {
    string? trace = response.Headers.TryGetValues(TraceHeader, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
    int status = (int)response.StatusCode;

    if (response.StatusCode == HttpStatusCode.OK)
    {
      return await ReadPdfAsync(response, trace, ct);
    }

    string body = await ReadBodyForLogAsync(response, ct);
    if (response.StatusCode == HttpStatusCode.BadRequest)
    {
      LogRejected(_logger, status, trace, body);
      if (body.Contains(PasswordMarker, StringComparison.OrdinalIgnoreCase))
      {
        throw new IngestionRejectedException(ConversionLimits.PasswordProtectedMessage);
      }

      string format = extension.TrimStart('.').ToUpperInvariant();
      throw new IngestionRejectedException(string.Create(CultureInfo.InvariantCulture, $"The file could not be converted. It may be damaged or not a {format} file."));
    }

    // 503 (busy), 500 (LibreOffice failed: also a corrupt file, see the spike) and anything else: try again later.
    LogFailed(_logger, status, trace, body);
    throw new ConversionFailedException(string.Create(CultureInfo.InvariantCulture, $"The converter answered {status}."));
  }

  private async Task<ConvertedDocument> ReadPdfAsync(HttpResponseMessage response, string? trace, CancellationToken ct)
  {
    if (response.Content.Headers.ContentLength > ConversionLimits.MaxOutputBytes)
    {
      throw new IngestionRejectedException(ConversionLimits.OutputTooLargeMessage);
    }

    // Deleted when closed, so every path that doesn't hand the stream over leaves nothing behind.
    FileStream file = new(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, BufferSize, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    try
    {
      await using (Stream body = await response.Content.ReadAsStreamAsync(ct))
      {
        byte[] buffer = new byte[BufferSize];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0)
        {
          total += read;
          if (total > ConversionLimits.MaxOutputBytes)
          {
            throw new IngestionRejectedException(ConversionLimits.OutputTooLargeMessage);
          }

          await file.WriteAsync(buffer.AsMemory(0, read), ct);
        }
      }

      file.Seek(0, SeekOrigin.Begin);
      byte[] head = new byte[PdfSignature.Length];
      int headRead = await file.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
      if (headRead != head.Length || !head.AsSpan().SequenceEqual(PdfSignature))
      {
        LogNotPdf(_logger, trace);
        throw new ConversionFailedException("The converter did not return a PDF.");
      }

      file.Seek(0, SeekOrigin.Begin);
      return new ConvertedDocument(file);
    }
    catch
    {
      await file.DisposeAsync();
      throw;
    }
  }

  private static async Task<string> ReadBodyForLogAsync(HttpResponseMessage response, CancellationToken ct)
  {
    string text = await response.Content.ReadAsStringAsync(ct);
    return text.Length <= MaxLoggedBodyLength ? text : text[..MaxLoggedBodyLength];
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Gotenberg rejected the file with status {Status} (trace {Trace}): {Body}")]
  private static partial void LogRejected(ILogger logger, int status, string? trace, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Gotenberg failed with status {Status} (trace {Trace}): {Body}")]
  private static partial void LogFailed(ILogger logger, int status, string? trace, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Gotenberg answered 200 but the body is not a PDF (trace {Trace})")]
  private static partial void LogNotPdf(ILogger logger, string? trace);
}