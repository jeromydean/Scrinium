using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Reads a file's metadata and a PDF's page texts through an Apache Tika server (ING-5). The
/// <see cref="HttpClient.BaseAddress"/> must end with <c>/</c>, e.g. <c>http://localhost:9998/</c>
/// (use <see cref="Http.BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// <para>
/// The server turns OCR off and skips embedded files for every request (<c>docker/tika/tika-config.json</c>; Tika
/// 4.x has no request headers for either), so an attachment never adds text, pages or metadata, and OCR waits for
/// ING-3. The file is sent with its stored content type; the uploader's file name is never sent.
/// </para>
/// <para>
/// Each request is sent once (<see cref="HttpResilience.DisableRetry"/>): when a file makes Tika's parser time out,
/// Tika drops the connection, which looks like any network error, and the ingestion stage's own retry is enough.
/// Only a 429 (every Tika fork is busy, nothing was parsed) is sent again after its <c>Retry-After</c>; when Tika stays
/// full, <see cref="ExtractorBusyException"/> tells the stage to come back later (ISSUE-18).
/// </para>
/// <para>
/// Answers (measured in <c>docs/benchmarks/ING-5.md</c>, Tika 4.x): 200 is read; a file Tika can't parse (encrypted,
/// empty) gives no metadata or <c>null</c> page texts, whether Tika says so with a 422 or, on <c>/meta</c>, with a 200
/// that carries <see cref="ContainerExceptionKey"/>. Bytes that Tika doesn't read as a PDF give <c>null</c> page
/// texts. Any other 4xx throws <see cref="ExtractionFailedException"/>; a 5xx (a parse timeout is a 503) throws
/// <see cref="HttpRequestException"/>.
/// </para>
/// </remarks>
public sealed partial class TikaExtractor : IFileMetadataExtractor, IPageTextExtractor
{
  /// <summary>The route that returns a file's metadata, relative to the base address.</summary>
  public const string MetadataPath = "meta";

  /// <summary>The route that returns a file's content as XHTML (<c>text/xml</c>), relative to the base address.</summary>
  public const string ContentPath = "tika/xml";

  /// <summary>The metadata key with which Tika 4.x reports, in a 200, that it couldn't parse the file.</summary>
  public const string ContainerExceptionKey = "tk:exception:container-exception";

  private readonly HttpClient _httpClient;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<TikaExtractor> _logger;

  public TikaExtractor(HttpClient httpClient, TimeProvider timeProvider, ILogger<TikaExtractor> logger)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _httpClient = httpClient;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <summary>
  /// Returns the file's metadata, mapped by <see cref="TikaMetadataMapper"/>; empty when Tika can't parse the file.
  /// <paramref name="fileName"/> is not sent.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="contentType"/> isn't a valid media type.</exception>
  /// <exception cref="ExtractionFailedException">Tika refused the request with a 4xx other than 422 and 429.</exception>
  /// <exception cref="ExtractorBusyException">Every Tika fork stayed busy (429).</exception>
  /// <exception cref="HttpRequestException">Tika failed (5xx) or couldn't be reached.</exception>
  public async Task<IReadOnlyList<MetadataEntry>> ExtractAsync(Stream fileStream, string fileName, string contentType, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentNullException.ThrowIfNull(fileName);
    MediaTypeHeaderValue type = ParseContentType(contentType);

    string? json = await SendAsync(MetadataPath, fileStream, type, "application/json", ct);
    if (json is null)
    {
      return [];
    }

    List<MetadataEntry> raw = ParseMetadata(json);
    MetadataEntry? exception = raw.Find(entry => string.Equals(entry.Key, ContainerExceptionKey, StringComparison.OrdinalIgnoreCase));
    if (exception is not null)
    {
      // The value is a Java stack trace; its first line names the problem.
      string firstLine = exception.Value.Split('\n', 2)[0];
      LogUnparseable(_logger, MetadataPath, firstLine.Length <= TikaRequest.MaxLoggedBodyLength ? firstLine : firstLine[..TikaRequest.MaxLoggedBodyLength]);
      return [];
    }

    return TikaMetadataMapper.Map(raw);
  }

  /// <inheritdoc/>
  /// <returns>One text per page; <c>null</c> when Tika can't parse the file or doesn't read it as a PDF.</returns>
  /// <exception cref="ExtractionFailedException">Tika refused the request with a 4xx other than 422 and 429, or answered with XML that isn't well-formed.</exception>
  /// <exception cref="ExtractorBusyException">Every Tika fork stayed busy (429).</exception>
  /// <exception cref="HttpRequestException">Tika failed (5xx) or couldn't be reached.</exception>
  public async Task<IReadOnlyList<string>?> ExtractPageTextsAsync(Stream pdf, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(pdf);

    string? xhtml = await SendAsync(ContentPath, pdf, new MediaTypeHeaderValue(ContentTypes.Pdf), "text/xml", ct);
    if (xhtml is null)
    {
      return null;
    }

    try
    {
      return TikaPageTextReader.ReadPdf(xhtml);
    }
    catch (XmlException ex)
    {
      throw new ExtractionFailedException("Tika's answer is not well-formed XML.", ex);
    }
  }

  /// <summary>
  /// Reads the JSON object of <c>PUT /meta</c>: each value is a string or an array of strings; each array item
  /// becomes its own pair, in order.
  /// </summary>
  /// <exception cref="ExtractionFailedException">The answer isn't a JSON object.</exception>
  private static List<MetadataEntry> ParseMetadata(string json)
  {
    List<MetadataEntry> pairs = [];
    try
    {
      using (JsonDocument document = JsonDocument.Parse(json))
      {
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
          throw new ExtractionFailedException("Tika's metadata answer is not a JSON object.");
        }

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
          if (property.Value.ValueKind == JsonValueKind.Array)
          {
            foreach (JsonElement item in property.Value.EnumerateArray())
            {
              AddValue(pairs, property.Name, item);
            }

            continue;
          }

          AddValue(pairs, property.Name, property.Value);
        }
      }
    }
    catch (JsonException ex)
    {
      throw new ExtractionFailedException("Tika's metadata answer is not valid JSON.", ex);
    }

    return pairs;
  }

  private static void AddValue(List<MetadataEntry> pairs, string key, JsonElement value)
  {
    string? text = value.ValueKind switch
    {
      JsonValueKind.String => value.GetString(),
      JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
      _ => null,
    };

    if (text is not null)
    {
      pairs.Add(new MetadataEntry(key, text));
    }
  }

  private static MediaTypeHeaderValue ParseContentType(string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);
    if (!MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? type))
    {
      throw new ArgumentException("The content type must be a valid media type, e.g. application/pdf.", nameof(contentType));
    }

    return type;
  }

  // Returns the body of a 200, or null for a 422.
  private async Task<string?> SendAsync(string path, Stream content, MediaTypeHeaderValue contentType, string accept, CancellationToken ct)
  {
    TikaAnswer answer = await TikaRequest.SendAsync(_httpClient, path, content, contentType, accept, _timeProvider, ct);
    int status = (int)answer.Status;
    if (answer.Status == HttpStatusCode.OK)
    {
      return answer.Body;
    }

    if (answer.Status == HttpStatusCode.UnprocessableEntity)
    {
      LogUnparseable(_logger, path, answer.BodyForLog);
      return null;
    }

    if (status is >= 400 and < 500)
    {
      LogRefused(_logger, path, status, answer.BodyForLog);
      throw new ExtractionFailedException(string.Create(CultureInfo.InvariantCulture, $"Tika answered {status} to {path}."));
    }

    LogFailed(_logger, path, status, answer.BodyForLog);
    throw new HttpRequestException(string.Create(CultureInfo.InvariantCulture, $"Tika answered {status} to {path}."), null, answer.Status);
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika could not parse the file ({Path}): {Body}")]
  private static partial void LogUnparseable(ILogger logger, string path, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika refused the request to {Path} with status {Status}: {Body}")]
  private static partial void LogRefused(ILogger logger, string path, int status, string body);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Tika failed on {Path} with status {Status}: {Body}")]
  private static partial void LogFailed(ILogger logger, string path, int status, string body);
}