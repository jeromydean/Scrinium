using System.Net;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Makes sure the live search index exists behind its alias (ADMIN-1) with every field of
/// <see cref="OpenSearchMapping"/>. The <see cref="HttpClient.BaseAddress"/> must point at the node. On the
/// first start it creates the first concrete index (<see cref="SearchIndexNames.Concrete"/>) with the alias in
/// the same request. OpenSearch can add fields to a live index but can't change a field's type, and its
/// analyzers are fixed when the index is created, so a field with another definition throws
/// <see cref="SearchMappingOutOfDateException"/>: only a rebuild fixes it.
/// </summary>
public sealed class OpenSearchIndexInitializer : ISearchSchemaInitializer
{
  private readonly HttpClient _httpClient;
  private readonly string _alias;
  private readonly string _aliasPath;
  private readonly TimeProvider _timeProvider;
  private readonly int _shards;
  private readonly int _replicas;
  private readonly string _refreshInterval;

  /// <summary>Creates the initializer for one alias.</summary>
  /// <param name="httpClient">A client whose base address is the node.</param>
  /// <param name="alias">The alias search and the indexer use.</param>
  /// <param name="timeProvider">Names the first concrete index.</param>
  /// <param name="shards">Primary shards of the first index.</param>
  /// <param name="replicas">Replicas of each primary of the first index.</param>
  /// <param name="refreshInterval">The first index's refresh interval.</param>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> or <paramref name="timeProvider"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="alias"/> or <paramref name="refreshInterval"/> is blank.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shards"/> is below 1 or <paramref name="replicas"/> is negative.</exception>
  public OpenSearchIndexInitializer(HttpClient httpClient, string alias, TimeProvider timeProvider, int shards = 1, int replicas = 0, string refreshInterval = "1s")
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(alias);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(replicas);
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);
    _httpClient = httpClient;
    _alias = alias;
    _aliasPath = Uri.EscapeDataString(alias);
    _timeProvider = timeProvider;
    _shards = shards;
    _replicas = replicas;
    _refreshInterval = refreshInterval;
  }

  /// <summary>
  /// Creates the first concrete index and the alias when there is no alias; otherwise adds the mapped fields the
  /// live index lacks. Throws <see cref="InvalidOperationException"/> when a concrete index has the alias's name,
  /// and <see cref="SearchMappingOutOfDateException"/> when a field exists with another type or analyzer.
  /// </summary>
  public async Task EnsureSchemaAsync(CancellationToken ct = default)
  {
    string? live = await OpenSearchHttp.GetAliasTargetAsync(_httpClient, _aliasPath, ct);
    if (live is null)
    {
      if (await OpenSearchHttp.ExistsAsync(_httpClient, _aliasPath, ct))
      {
        throw new InvalidOperationException(
          "OpenSearch has an index named '" + _alias + "', which is now the alias's name. Reset the dev stack (.\\docker\\down.ps1 -Volumes, then .\\docker\\up.ps1).");
      }

      string first = SearchIndexNames.Concrete(_alias, _timeProvider.GetUtcNow());
      JsonObject body = OpenSearchMapping.BuildCreateIndexBody(_shards, _replicas, _refreshInterval);
      body["aliases"] = new JsonObject { [_alias] = new JsonObject() };
      await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Put, Uri.EscapeDataString(first), body, ct);
      return;
    }

    string livePath = Uri.EscapeDataString(live);
    JsonObject properties = await GetPropertiesAsync(livePath, ct);
    JsonObject missing = new();
    foreach (OpenSearchFieldMapping field in OpenSearchMapping.Fields)
    {
      if (properties[field.Name] is not JsonObject existing)
      {
        missing[field.Name] = field.ToJson();
      }
      else if (!field.Matches(existing))
      {
        throw new SearchMappingOutOfDateException(
          "Field '" + field.Name + "' of index '" + live + "' is " + existing.ToJsonString() + ", not " + field.ToJson().ToJsonString() + ". Rebuild the search index.")
        {
          Field = field.Name,
        };
      }
    }

    if (missing.Count > 0)
    {
      await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Put, livePath + "/_mapping", new JsonObject { ["properties"] = missing }, ct);
    }
  }

  // The live index's mapped fields.
  private async Task<JsonObject> GetPropertiesAsync(string livePath, CancellationToken ct)
  {
    (HttpStatusCode _, string body) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, livePath + "/_mapping", null, ct);

    // { "<index>": { "mappings": { "properties": { … } } } }
    JsonNode? root = JsonNode.Parse(body);
    JsonObject? index = root is JsonObject indices && indices.Count > 0 ? indices.First().Value as JsonObject : null;
    return index?["mappings"]?["properties"] as JsonObject ?? new JsonObject();
  }
}