using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Creates the OpenSearch index from <see cref="OpenSearchMapping"/> (SEARCH-12 spike). The
/// <see cref="HttpClient.BaseAddress"/> must point at the node, like <see cref="OpenSearchSearchService"/>'s.
/// OpenSearch can add fields to a live index but can't change a field's type, and its analyzers are fixed
/// when the index is created, so a field with another definition (or one whose analyzer the index lacks)
/// needs <see cref="ResetAsync"/>, which deletes and recreates the index.
/// </summary>
public sealed class OpenSearchIndexInitializer : ISearchSchemaInitializer
{
  private readonly HttpClient _httpClient;
  private readonly string _indexName;
  private readonly string _indexPath;
  private readonly int _shards;
  private readonly int _replicas;
  private readonly string _refreshInterval;

  /// <summary>Creates the initializer for one index.</summary>
  /// <param name="httpClient">A client whose base address is the node.</param>
  /// <param name="indexName">The index name.</param>
  /// <param name="shards">Primary shards when the index is created.</param>
  /// <param name="replicas">Replicas of each primary when the index is created.</param>
  /// <param name="refreshInterval">The index's refresh interval when it is created.</param>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="indexName"/> or <paramref name="refreshInterval"/> is blank.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shards"/> is below 1 or <paramref name="replicas"/> is negative.</exception>
  public OpenSearchIndexInitializer(HttpClient httpClient, string indexName, int shards = 1, int replicas = 0, string refreshInterval = "1s")
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
    ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(replicas);
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);
    _httpClient = httpClient;
    _indexName = indexName;
    _indexPath = Uri.EscapeDataString(indexName);
    _shards = shards;
    _replicas = replicas;
    _refreshInterval = refreshInterval;
  }

  /// <summary>
  /// Creates the index when it doesn't exist; otherwise adds the mapped fields it lacks. Throws
  /// <see cref="InvalidOperationException"/> when a field exists with another type or analyzer.
  /// </summary>
  public async Task EnsureSchemaAsync(CancellationToken ct = default)
  {
    JsonObject? properties = await GetPropertiesAsync(ct);
    if (properties is null)
    {
      await CreateAsync(ct);
      return;
    }

    JsonObject missing = new();
    foreach (OpenSearchFieldMapping field in OpenSearchMapping.Fields)
    {
      if (properties[field.Name] is not JsonObject existing)
      {
        missing[field.Name] = field.ToJson();
      }
      else if (!field.Matches(existing))
      {
        throw new InvalidOperationException(
          "Field '" + field.Name + "' of index '" + _indexName + "' is " + existing.ToJsonString() + ", not " + field.ToJson().ToJsonString() + ". Rebuild the index.");
      }
    }

    if (missing.Count > 0)
    {
      await SendAsync(HttpMethod.Put, _indexPath + "/_mapping", new JsonObject { ["properties"] = missing }, ct);
    }
  }

  /// <summary>Deletes the index (if it exists) and creates it empty from the current mapping.</summary>
  public async Task ResetAsync(CancellationToken ct = default)
  {
    using (HttpResponseMessage response = await _httpClient.DeleteAsync(_indexPath, ct))
    {
      if (response.StatusCode != HttpStatusCode.NotFound)
      {
        response.EnsureSuccessStatusCode();
      }
    }

    await CreateAsync(ct);
  }

  // The index's mapped fields, or null when the index doesn't exist.
  private async Task<JsonObject?> GetPropertiesAsync(CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(_indexPath + "/_mapping", ct))
    {
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        return null;
      }

      response.EnsureSuccessStatusCode();

      // { "<index>": { "mappings": { "properties": { … } } } }; the key is the concrete index's name.
      JsonNode? root = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
      JsonObject? index = root is JsonObject indices && indices.Count > 0 ? indices.First().Value as JsonObject : null;
      return index?["mappings"]?["properties"] as JsonObject ?? new JsonObject();
    }
  }

  private Task CreateAsync(CancellationToken ct) =>
    SendAsync(HttpMethod.Put, _indexPath, OpenSearchMapping.BuildCreateIndexBody(_shards, _replicas, _refreshInterval), ct);

  private async Task SendAsync(HttpMethod method, string url, JsonObject body, CancellationToken ct)
  {
    using (HttpRequestMessage request = new(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") })
    using (HttpResponseMessage response = await _httpClient.SendAsync(request, ct))
    {
      if (!response.IsSuccessStatusCode)
      {
        throw new HttpRequestException(
          method + " " + url + " failed with " + (int)response.StatusCode + ": " + await response.Content.ReadAsStringAsync(ct),
          null,
          response.StatusCode);
      }
    }
  }
}