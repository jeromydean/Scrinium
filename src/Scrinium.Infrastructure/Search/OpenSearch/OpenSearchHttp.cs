using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>Small request helpers shared by the OpenSearch admin classes (ADMIN-1).</summary>
internal static class OpenSearchHttp
{
  /// <summary>
  /// Sends a request with an optional JSON body and returns the response text. Throws with OpenSearch's answer
  /// when the status is not a success and not one of <paramref name="alsoAccepted"/>.
  /// </summary>
  public static async Task<(HttpStatusCode Status, string Body)> SendAsync(
    HttpClient client,
    HttpMethod method,
    string url,
    JsonNode? body,
    CancellationToken ct,
    params HttpStatusCode[] alsoAccepted)
  {
    using (HttpRequestMessage request = new(method, url))
    {
      if (body is not null)
      {
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
      }

      using (HttpResponseMessage response = await client.SendAsync(request, ct))
      {
        string text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode && !alsoAccepted.Contains(response.StatusCode))
        {
          throw new HttpRequestException(method + " " + url + " failed with " + (int)response.StatusCode + ": " + text, null, response.StatusCode);
        }

        return (response.StatusCode, text);
      }
    }
  }

  /// <summary>The concrete index behind <paramref name="aliasPath"/> (already escaped), or <c>null</c> when the alias doesn't exist.</summary>
  public static async Task<string?> GetAliasTargetAsync(HttpClient client, string aliasPath, CancellationToken ct)
  {
    (HttpStatusCode status, string body) = await SendAsync(client, HttpMethod.Get, "_alias/" + aliasPath, null, ct, HttpStatusCode.NotFound);
    if (status == HttpStatusCode.NotFound)
    {
      return null;
    }

    // { "<index>": { "aliases": { "<alias>": {} } } }; with two (a half-finished move) the newest name sorts last.
    using (JsonDocument doc = JsonDocument.Parse(body))
    {
      return doc.RootElement.ValueKind == JsonValueKind.Object
        ? doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).LastOrDefault()
        : null;
    }
  }

  /// <summary><c>true</c> when an index (or alias) named <paramref name="indexPath"/> (already escaped) exists.</summary>
  public static async Task<bool> ExistsAsync(HttpClient client, string indexPath, CancellationToken ct)
  {
    (HttpStatusCode status, _) = await SendAsync(client, HttpMethod.Head, indexPath, null, ct, HttpStatusCode.NotFound);
    return status != HttpStatusCode.NotFound;
  }
}