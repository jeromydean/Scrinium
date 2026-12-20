using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Scrinium.Client.Api;

namespace Scrinium.Client;

/// <summary>
/// <see cref="IScriniumApiClient"/> over HTTP. The <see cref="HttpClient.BaseAddress"/> must be the
/// API's address ending with <c>/</c> (use <see cref="BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// The <see cref="HttpClient.Timeout"/> bounds uploads (<see cref="ClientServiceCollectionExtensions.UploadTimeout"/>);
/// every other call is also cut off after <see cref="ClientServiceCollectionExtensions.ApiTimeout"/>.
/// </remarks>
public sealed class ScriniumApiClient : IScriniumApiClient
{
  // The API has no anonymous endpoint; an unauthenticated search answers 401 when the API is up.
  private const string ProbePath = "api/search?limit=1";
  private const string SearchPath = "api/search";
  private const string UploadPath = "api/documents/upload";
  private const string BundlesPath = "api/bundles/";
  private const string SheetsPath = "api/sheets/";
  private const int MaxServerMessageLength = 300;

  private const string UnreachableMessage = "The API cannot be reached.";
  private const string UnreadableMessage = "The API's answer could not be read.";

  /// <summary>The largest page PDF the client accepts (the upload limit).</summary>
  public const long MaxPagePdfBytes = 50L * 1024 * 1024;

  /// <summary>The sentence shown when a page's rendition is missing (404).</summary>
  public const string PageNotAvailableMessage = "This page isn't available.";

  /// <summary>The sentence shown when a page is larger than <see cref="MaxPagePdfBytes"/>.</summary>
  public const string PageTooLargeMessage = "This page is too large to show (over 50 MB).";

  /// <summary>The largest thumbnail the client accepts.</summary>
  public const long MaxThumbnailBytes = 2L * 1024 * 1024;

  /// <summary>The sentence shown when a sheet's thumbnail is missing (404).</summary>
  public const string ThumbnailNotAvailableMessage = "This thumbnail isn't available.";

  /// <summary>The sentence shown when a thumbnail is larger than <see cref="MaxThumbnailBytes"/>.</summary>
  public const string ThumbnailTooLargeMessage = "This thumbnail is too large to show (over 2 MB).";

  private readonly HttpClient _httpClient;

  public ScriniumApiClient(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<ApiStatus> ProbeAsync(CancellationToken ct = default)
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(ProbePath, timeout.Token))
      {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
          return ApiStatus.SignInRequired;
        }

        return response.IsSuccessStatusCode ? ApiStatus.Reachable : ApiStatus.Error;
      }
    }
    catch (HttpRequestException)
    {
      return ApiStatus.Unreachable;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      // Not the caller's cancellation: a timeout.
      return ApiStatus.Unreachable;
    }
  }

  public async Task<SearchPage> SearchAsync(string query, SearchFilters filters, int offset, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(filters);

    List<KeyValuePair<string, string>> parameters =
    [
      new("q", query),
      new("offset", offset.ToString(CultureInfo.InvariantCulture)),
      new("limit", limit.ToString(CultureInfo.InvariantCulture)),
    ];
    AddFilterParameters(parameters, filters);
    string path = SearchPath + BuildQueryString(parameters);

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        SearchPage? page = await ReadJsonAsync<SearchPage>(response, timeout.Token);
        if (page?.Hits is null)
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return page;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  /// <remarks><paramref name="content"/> is read to its end and disposed with the request.</remarks>
  public async Task<Guid> UploadAsync(Stream content, string fileName, string contentType, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(content);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    try
    {
      using (MultipartFormDataContent form = new())
      {
        StreamContent file = new(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);

        // Bounded by the HttpClient's timeout (UploadTimeout), not by ApiTimeout.
        using (HttpResponseMessage response = await _httpClient.PostAsync(UploadPath, form, ct))
        {
          await ThrowIfFailedAsync(response, ct);
          string body = await response.Content.ReadAsStringAsync(ct);
          return ParseBundleId(body) ?? throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public async Task<BundleSheets> GetBundleSheetsAsync(Guid bundleId, CancellationToken ct = default)
  {
    string path = BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/sheets";

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        BundleSheets? bundle = await ReadJsonAsync<BundleSheets>(response, timeout.Token);
        // A missing number reads as 0; every bundle has a number of at least 1.
        if (bundle?.Sheets is null || bundle.DocumentNumber < 1)
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return bundle;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<byte[]> GetPagePdfAsync(Guid sheetId, CancellationToken ct = default) =>
    GetRenditionAsync(sheetId, "page", new RenditionLimits(MaxPagePdfBytes, PageNotAvailableMessage, PageTooLargeMessage), ct);

  public Task<byte[]> GetThumbnailAsync(Guid sheetId, CancellationToken ct = default) =>
    GetRenditionAsync(sheetId, "thumbnail", new RenditionLimits(MaxThumbnailBytes, ThumbnailNotAvailableMessage, ThumbnailTooLargeMessage), ct);

  private async Task<byte[]> GetRenditionAsync(Guid sheetId, string kind, RenditionLimits limits, CancellationToken ct)
  {
    string path = SheetsPath + Uri.EscapeDataString(sheetId.ToString()) + "/renditions/" + Uri.EscapeDataString(kind);

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
      {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
          throw new ScriniumApiException(limits.NotAvailableMessage, response.StatusCode);
        }

        await ThrowIfFailedAsync(response, timeout.Token);
        if (response.Content.Headers.ContentLength > limits.MaxBytes)
        {
          throw new ScriniumApiException(limits.TooLargeMessage, response.StatusCode);
        }

        return await ReadLimitedAsync(response, limits, timeout.Token);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  /// <summary>
  /// Reads the new bundle's id from the upload answer: <c>{"bundleId": {"value": "&lt;guid&gt;"}}</c>
  /// or <c>{"bundleId": "&lt;guid&gt;"}</c>.
  /// </summary>
  /// <param name="json">The response body.</param>
  /// <returns>The id, or <c>null</c> when the body has none.</returns>
  public static Guid? ParseBundleId(string json)
  {
    ArgumentNullException.ThrowIfNull(json);

    try
    {
      using (JsonDocument document = JsonDocument.Parse(json))
      {
        if (document.RootElement.ValueKind != JsonValueKind.Object
          || !document.RootElement.TryGetProperty("bundleId", out JsonElement bundleId))
        {
          return null;
        }

        JsonElement value = bundleId;
        if (bundleId.ValueKind == JsonValueKind.Object && !bundleId.TryGetProperty("value", out value))
        {
          return null;
        }

        return value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out Guid id) ? id : null;
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }

  /// <summary>Returns the sentence shown for a failed status code.</summary>
  /// <param name="statusCode">The API's status code.</param>
  /// <param name="body">The response body; used for 400, whose text comes from the server.</param>
  public static string DescribeError(HttpStatusCode statusCode, string? body) => statusCode switch
  {
    HttpStatusCode.Unauthorized => "Sign in again: the API didn't accept your sign-in.",
    HttpStatusCode.Forbidden => "Your account has no access to Scrinium documents.",
    HttpStatusCode.NotFound => "Not found.",
    HttpStatusCode.BadRequest when ReadServerMessage(body) is { } message => message,
    _ => string.Format(CultureInfo.InvariantCulture, "The API answered with an error ({0}).", (int)statusCode),
  };

  private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
  {
    if (response.IsSuccessStatusCode)
    {
      return;
    }

    string body = await response.Content.ReadAsStringAsync(ct);
    throw new ScriniumApiException(DescribeError(response.StatusCode, body), response.StatusCode);
  }

  private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
  {
    try
    {
      return await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct);
    }
    catch (JsonException ex)
    {
      throw new ScriniumApiException(UnreadableMessage, response.StatusCode, ex);
    }
  }

  // Reads the body, giving up as soon as it grows past the limit (a missing or wrong
  // Content-Length can't make the client buffer more than that).
  private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, RenditionLimits limits, CancellationToken ct)
  {
    using (Stream body = await response.Content.ReadAsStreamAsync(ct))
    using (MemoryStream buffer = new())
    {
      byte[] chunk = new byte[81920];
      int read;
      while ((read = await body.ReadAsync(chunk, ct)) > 0)
      {
        if (buffer.Length + read > limits.MaxBytes)
        {
          throw new ScriniumApiException(limits.TooLargeMessage, response.StatusCode);
        }

        buffer.Write(chunk, 0, read);
      }

      return buffer.ToArray();
    }
  }

  // A ProblemDetails "detail", a JSON string (Results.BadRequest("...")), or the plain body.
  private static string? ReadServerMessage(string? body)
  {
    if (string.IsNullOrWhiteSpace(body))
    {
      return null;
    }

    string message = body;
    try
    {
      using (JsonDocument document = JsonDocument.Parse(body))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.String)
        {
          message = root.GetString() ?? string.Empty;
        }
        else if (root.ValueKind == JsonValueKind.Object
          && root.TryGetProperty("detail", out JsonElement detail)
          && detail.ValueKind == JsonValueKind.String)
        {
          message = detail.GetString() ?? string.Empty;
        }
      }
    }
    catch (JsonException)
    {
      // Plain text: shown as it is.
    }

    message = message.Trim();
    if (message.Length == 0)
    {
      return null;
    }

    return message.Length <= MaxServerMessageLength ? message : message[..MaxServerMessageLength];
  }

  private static CancellationTokenSource CreateApiTimeout(CancellationToken ct)
  {
    CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(ClientServiceCollectionExtensions.ApiTimeout);
    return timeout;
  }

  // Every key and value goes through Uri.EscapeDataString.
  // One parameter per value; each name and value is escaped by BuildQueryString.
  private static void AddFilterParameters(List<KeyValuePair<string, string>> parameters, SearchFilters filters)
  {
    parameters.AddRange(filters.DocumentNumbers.Select(n => new KeyValuePair<string, string>("documentNumber", n.ToString(CultureInfo.InvariantCulture))));
    parameters.AddRange(filters.ContentTypes.Select(t => new KeyValuePair<string, string>("contentType", t)));
    AddIfSet(parameters, "fileName", filters.FileName);
    AddIfSet(parameters, "author", filters.Author);
    AddIfSet(parameters, "createdFrom", FormatDay(filters.CreatedFrom));
    AddIfSet(parameters, "createdTo", FormatDay(filters.CreatedTo));
    AddIfSet(parameters, "uploadedFrom", FormatDay(filters.UploadedFrom));
    AddIfSet(parameters, "uploadedTo", FormatDay(filters.UploadedTo));
    parameters.AddRange(filters.UploadedBy.Select(u => new KeyValuePair<string, string>("uploadedBy", u)));
    parameters.AddRange(filters.FileMeta.Select(p => new KeyValuePair<string, string>("fileMeta", string.Concat(p.Key, "=", p.Value))));
  }

  private static void AddIfSet(List<KeyValuePair<string, string>> parameters, string name, string? value)
  {
    if (!string.IsNullOrWhiteSpace(value))
    {
      parameters.Add(new KeyValuePair<string, string>(name, value));
    }
  }

  private static string? FormatDay(DateOnly? day) =>
    day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

  private static string BuildQueryString(IReadOnlyList<KeyValuePair<string, string>> parameters)
  {
    StringBuilder builder = new();
    foreach (KeyValuePair<string, string> parameter in parameters)
    {
      builder.Append(builder.Length == 0 ? '?' : '&')
        .Append(Uri.EscapeDataString(parameter.Key))
        .Append('=')
        .Append(Uri.EscapeDataString(parameter.Value));
    }

    return builder.ToString();
  }
}