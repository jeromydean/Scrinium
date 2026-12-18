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
  private const int MaxServerMessageLength = 300;

  private const string UnreachableMessage = "The API cannot be reached.";
  private const string UnreadableMessage = "The API's answer could not be read.";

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

  public async Task<SearchPage> SearchAsync(string query, int offset, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);

    string path = SearchPath + BuildQueryString(
    [
      new("q", query),
      new("offset", offset.ToString(CultureInfo.InvariantCulture)),
      new("limit", limit.ToString(CultureInfo.InvariantCulture)),
    ]);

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