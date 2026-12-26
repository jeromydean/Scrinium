using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Engines;

/// <summary>
/// OpenSearch under the benchmark (SEARCH-12b): the production mapping (<see cref="OpenSearchMapping"/>)
/// plus the benchmark fields, one primary shard and no replicas, variant C only. A sheet's
/// <c>bench_sheet_tokens</c> are also written to the production <c>access_tokens</c>, so each request is
/// the one production sent before SEARCH-24 (<see cref="PreviousRequests"/>), without highlighting.
/// Writes route by bundle; documents without a bundle (containers, the meta document) by their own id.
/// </summary>
public sealed class OpenSearchBenchEngine : IBenchEngine
{
  /// <summary>
  /// The share an empty search's count may be off. SEARCH-12a measured up to 0.52% at 200,000 bundles with
  /// <c>precision_threshold</c> 40,000; 1% leaves room for other bundle sets.
  /// </summary>
  public const double Tolerance = 0.01;

  /// <summary>How many tags and uploaders the facets requests count (the panel's top 10).</summary>
  public const int FacetLimit = 10;

  private readonly HttpClient _httpClient;
  private readonly string _indexPath;
  private readonly TimeProvider _time;
  private readonly BenchProperties _properties;
  private readonly IndexLayout _layout;

  /// <summary>Creates the engine.</summary>
  /// <param name="httpClient">A client whose base address is the node, ending in <c>/</c>.</param>
  /// <param name="indexName">The benchmark index.</param>
  /// <param name="time">The clock round trips are timed with.</param>
  /// <param name="properties">The generated properties, whose ids the filtered facets request selects.</param>
  /// <param name="layout">Which documents the index holds; decides its mapping.</param>
  public OpenSearchBenchEngine(HttpClient httpClient, string indexName, TimeProvider time, BenchProperties properties, IndexLayout layout = IndexLayout.Acl)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(properties);
    _httpClient = httpClient;
    IndexName = indexName;
    _indexPath = Uri.EscapeDataString(indexName);
    _time = time;
    _properties = properties;
    _layout = layout;
  }

  public string Name => "OpenSearch";

  public string IndexName { get; }

  public double CountTolerance => Tolerance;

  public IReadOnlyList<AclVariant> SupportedVariants { get; } = [AclVariant.SheetTokens];

  /// <summary>
  /// The body that creates the benchmark index: the production settings and mapping with refresh off
  /// while loading, plus the benchmark fields. With <see cref="IndexLayout.BundleEntries"/> also the bundle text:
  /// analyzed like page text, <see cref="BundleRequests.PageGap"/> positions between two pages, and left out of <c>_source</c>.
  /// </summary>
  public static JsonObject BuildCreateIndexBody(IndexLayout layout = IndexLayout.Acl)
  {
    JsonObject body = OpenSearchMapping.BuildCreateIndexBody(shards: 1, replicas: 0, refreshInterval: "-1");
    JsonObject properties = body["mappings"]!["properties"]!.AsObject(); // Always set by BuildCreateIndexBody.
    // The world's bundle, container and meta documents. The benchmark's own kinds and bundle entries came before
    // production's (SEARCH-24), so it keeps its own fields for them, and the anchor flag production dropped.
    body["mappings"]!.AsObject().Remove("_source");
    properties[BenchFields.BundleAnchor] = new JsonObject { ["type"] = "boolean" };
    properties[BenchFields.DocType] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.CreatedAt] = new JsonObject { ["type"] = "date" };
    properties[BenchFields.BundleAccessTokens] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.ContainerId] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.Override] = new JsonObject { ["type"] = "boolean" };
    properties[BenchFields.OverrideTokens] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.SheetTokens] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.ContainerTokens] = new JsonObject { ["type"] = "keyword" };
    properties[BenchFields.Meta] = new JsonObject { ["type"] = "keyword", ["index"] = false, ["doc_values"] = false };
    if (layout == IndexLayout.BundleEntries)
    {
      properties[BenchFields.BundleText] = new JsonObject
      {
        ["type"] = "text",
        ["analyzer"] = OpenSearchMapping.PageTextAnalyzer,
        ["position_increment_gap"] = BundleRequests.PageGap,
      };
      body["mappings"]!["_source"] = new JsonObject { ["excludes"] = new JsonArray(BenchFields.BundleText) }; // Set above.
    }

    return body;
  }

  /// <summary>
  /// Builds the NDJSON bulk body for <paramref name="documents"/>: each routed by its <c>bundle_id</c>, or
  /// by its <c>id</c> when it has none; a sheet also gets <c>access_tokens</c> from <c>bench_sheet_tokens</c>.
  /// </summary>
  /// <exception cref="ArgumentException">A document has no <c>id</c>.</exception>
  public static string BuildBulkBody(IEnumerable<Dictionary<string, object>> documents)
  {
    ArgumentNullException.ThrowIfNull(documents);

    StringBuilder body = new();
    foreach (Dictionary<string, object> document in documents)
    {
      if (!document.TryGetValue(OpenSearchFields.IdField, out object? idValue) || idValue is not string id)
      {
        throw new ArgumentException("Every document needs a string id.", nameof(documents));
      }

      string routing = document.TryGetValue(OpenSearchFields.BundleIdField, out object? bundle) && bundle is string bundleId ? bundleId : id;
      Dictionary<string, object> source = document;
      if (document.TryGetValue(BenchFields.SheetTokens, out object? tokens))
      {
        source = new Dictionary<string, object>(document) { [OpenSearchFields.AccessTokensField] = tokens };
      }

      body.Append(JsonSerializer.Serialize(new { index = new Dictionary<string, string> { ["_id"] = id, ["routing"] = routing } })).Append('\n');
      body.Append(JsonSerializer.Serialize(source)).Append('\n');
    }

    return body.ToString();
  }

  /// <summary>
  /// Builds one search request: the production body for <paramref name="tokens"/> without highlighting, in the
  /// given <paramref name="shape"/> (matching pages per hit as the API's default, and the sheet count on
  /// or off). The facet kinds use <see cref="BuildFacetsBody"/> instead.
  /// </summary>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shape"/> isn't a known shape.</exception>
  public static JsonObject BuildSearchBody(QueryKind kind, string? userQuery, IReadOnlyList<string> tokens, int rows, RequestShape shape = RequestShape.Production)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    if (!RequestShapes.All.Contains(shape))
    {
      throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown request shape.");
    }

    int matchingPages = shape.HasMatchingPages() ? RequestShapes.MatchingPagesPerHit : 0;
    JsonObject body = PreviousRequests.BuildSearch(new SheetSearchRequest(userQuery ?? string.Empty, 0, rows, SheetSearchFilters.None, MatchingPages: matchingPages), tokens);
    body.Remove("highlight");
    switch (shape)
    {
      case RequestShape.Before:
      case RequestShape.MatchingPages:
        body["track_total_hits"] = false;
        break;
      case RequestShape.ExactSheetCount:
        body["track_total_hits"] = true;
        break;
    }

    if (kind.IsFacets())
    {
      throw new ArgumentException("The facet kinds use BuildFacetsBody.", nameof(kind));
    }

    return body;
  }

  /// <summary>The facets request (POC-6) of a facet kind, sent as <see cref="PreviousRequests.BuildFacets"/> builds it.</summary>
  public static SheetFacetRequest FacetRequest(QueryKind kind, BenchProperties properties)
  {
    ArgumentNullException.ThrowIfNull(properties);
    DateOnly today = DateOnly.FromDateTime(BenchProperties.UploadsEndAt.UtcDateTime.AddDays(-1));
    SheetSearchFilters filters = kind switch
    {
      QueryKind.Facet => SheetSearchFilters.None,
      QueryKind.FacetFiltered => new SheetSearchFilters
      {
        DocumentTypeIds = [Guid.Parse(properties.DocumentTypeId(0))],
        TagIds = [Guid.Parse(properties.TagId(0))],
        UploadedFrom = today.AddDays(-(UploadHistogramSpan.DefaultDays - 1)),
        UploadedTo = today,
      },
      _ => throw new ArgumentException("Only the facet kinds send a facets request.", nameof(kind)),
    };

    return new SheetFacetRequest(
      string.Empty,
      filters,
      "UTC",
      UploadHistogramSpan.For(filters.UploadedFrom, filters.UploadedTo, today),
      FacetLimit,
      FacetLimit,
      CallerPrincipalId: null);
  }

  /// <summary>The facets body of a facet kind for <paramref name="tokens"/>.</summary>
  /// <exception cref="ArgumentException">There are no usable tokens, or the kind isn't a facet kind.</exception>
  public static JsonObject BuildFacetsBody(QueryKind kind, IReadOnlyList<string> tokens, BenchProperties properties) =>
    PreviousRequests.BuildFacets(FacetRequest(kind, properties), tokens);

  /// <summary>
  /// Reads a facets response: <c>took</c>, and as the count the sum of the document type counts ("No type"
  /// included), which is every bundle the request matches with the type filter left out.
  /// </summary>
  public static SelectResult ParseFacets(string body, double roundTripMs)
  {
    ArgumentNullException.ThrowIfNull(body);
    SheetFacetResult result = PreviousRequests.ParseFacets(body, HistogramInterval.Day);
    return new SelectResult((int)result.TookMs, result.DocumentTypes.Sum(c => c.Count), roundTripMs, []);
  }

  /// <summary>Reads a search response: <c>took</c>, the bundle count and, if asked, the hits' bundle ids.</summary>
  /// <exception cref="KeyNotFoundException">The response lacks <c>took</c> or the bundle count.</exception>
  public static SelectResult ParseSearch(string body, double roundTripMs, bool readBundleIds)
  {
    ArgumentNullException.ThrowIfNull(body);
    using (JsonDocument document = JsonDocument.Parse(body))
    {
      JsonElement root = document.RootElement;
      int took = root.GetProperty("took").GetInt32();
      long bundles = root.GetProperty("aggregations").GetProperty("bundles").GetProperty("value").GetInt64();
      List<string> ids = [];
      if (readBundleIds)
      {
        foreach (JsonElement hit in root.GetProperty("hits").GetProperty("hits").EnumerateArray())
        {
          ids.Add(hit.GetProperty("_source").GetProperty(OpenSearchFields.BundleIdField).GetString() ?? throw new InvalidOperationException("A hit has a null bundle_id."));
        }
      }

      return new SelectResult(took, bundles, roundTripMs, ids);
    }
  }

  public Task IndexAsync(IReadOnlyCollection<Dictionary<string, object>> documents, CancellationToken ct) => IndexTimedAsync(documents, ct);

  /// <summary>Indexes documents like <see cref="IndexAsync"/> and returns OpenSearch's own time (<c>took</c>), in milliseconds.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="documents"/> is null.</exception>
  public async Task<long> IndexTimedAsync(IReadOnlyCollection<Dictionary<string, object>> documents, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(documents);
    if (documents.Count == 0)
    {
      return 0;
    }

    string body = await SendAsync(HttpMethod.Post, _indexPath + "/_bulk", BuildBulkBody(documents), "application/x-ndjson", ct);
    OpenSearchBulk.ThrowIfAnyItemFailed(body);
    return JsonNode.Parse(body)?["took"]?.GetValue<long>() ?? 0;
  }

  public Task CommitAsync(CancellationToken ct) => SendAsync(HttpMethod.Post, _indexPath + "/_refresh", null, null, ct);

  public async Task<bool> ExistsAsync(CancellationToken ct) => await StatusAsync(ct) is not null;

  public async Task PrepareAsync(CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.DeleteAsync(_indexPath, ct))
    {
      if (response.StatusCode != HttpStatusCode.NotFound)
      {
        await EnsureSuccessAsync(response, _indexPath, ct);
      }
    }

    await SendAsync(HttpMethod.Put, _indexPath, BuildCreateIndexBody(_layout).ToJsonString(), "application/json", ct);
  }

  public Task FinishLoadAsync(CancellationToken ct)
  {
    // Back to the production refresh interval once the load is done; with no writes it costs nothing.
    string settings = new JsonObject { ["index"] = new JsonObject { ["refresh_interval"] = "1s" } }.ToJsonString();
    return SendAsync(HttpMethod.Put, _indexPath + "/_settings", settings, "application/json", ct);
  }

  public async Task<SelectResult> SearchAsync(AclVariant variant, QueryKind kind, string? userQuery, IReadOnlyList<string> tokens, int rows, bool readBundleIds, RequestShape shape, CancellationToken ct)
  {
    if (variant != AclVariant.SheetTokens)
    {
      throw new InvalidOperationException("OpenSearch runs variant C only.");
    }

    bool facets = kind.IsFacets();
    string request = (facets ? BuildFacetsBody(kind, tokens, _properties) : BuildSearchBody(kind, userQuery, tokens, rows, shape)).ToJsonString();
    long started = _time.GetTimestamp();
    string body = await SendAsync(HttpMethod.Post, _indexPath + "/_search", request, "application/json", ct);
    double roundTrip = _time.GetElapsedTime(started).TotalMilliseconds;
    return facets ? ParseFacets(body, roundTrip) : ParseSearch(body, roundTrip, readBundleIds);
  }

  /// <summary>Sends one <c>_search</c> body and returns the answer's text and the round trip in milliseconds.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
  public async Task<(string Json, double RoundTripMs)> SendSearchAsync(JsonObject body, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(body);
    string request = body.ToJsonString();
    long started = _time.GetTimestamp();
    string json = await SendAsync(HttpMethod.Post, _indexPath + "/_search", request, "application/json", ct);
    return (json, _time.GetElapsedTime(started).TotalMilliseconds);
  }

  /// <summary>Flushes, then waits until no merge runs, so the size on disk and the searches after it are settled.</summary>
  public async Task SettleAsync(CancellationToken ct)
  {
    await SendAsync(HttpMethod.Post, _indexPath + "/_flush", null, null, ct);
    while (true)
    {
      string stats = await SendAsync(HttpMethod.Get, _indexPath + "/_stats/merge", null, null, ct);
      if ((JsonNode.Parse(stats)?["_all"]?["primaries"]?["merges"]?["current"]?.GetValue<long>() ?? 0) == 0)
      {
        // Merged-away segments stay on disk, and in the size, until a refresh and a flush let go of them.
        await CommitAsync(ct);
        await SendAsync(HttpMethod.Post, _indexPath + "/_flush", null, null, ct);
        return;
      }

      await Task.Delay(TimeSpan.FromSeconds(1), _time, ct);
    }
  }

  /// <summary>Merges the index into one segment, which drops everything only kept until a merge, then settles.</summary>
  public async Task MergeToOneSegmentAsync(CancellationToken ct)
  {
    await SendAsync(HttpMethod.Post, BenchUrls.Build(_indexPath + "/_forcemerge", BenchUrls.Param("max_num_segments", "1")), null, null, ct);
    await SettleAsync(ct);
  }

  public Task ClearCachesAsync(CancellationToken ct) => SendAsync(HttpMethod.Post, _indexPath + "/_cache/clear", null, null, ct);

  public async Task<IndexStatus?> StatusAsync(CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(_indexPath + "/_stats/docs,store,segments", ct))
    {
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        return null;
      }

      await EnsureSuccessAsync(response, _indexPath, ct);
      using (JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)))
      {
        JsonElement primaries = document.RootElement.GetProperty("_all").GetProperty("primaries");
        return new IndexStatus(
          primaries.GetProperty("docs").GetProperty("count").GetInt64(),
          primaries.GetProperty("store").GetProperty("size_in_bytes").GetInt64(),
          primaries.GetProperty("segments").GetProperty("count").GetInt32());
      }
    }
  }

  public async Task<EngineSystemInfo> SystemInfoAsync(CancellationToken ct)
  {
    string root = await SendAsync(HttpMethod.Get, string.Empty, null, null, ct);
    string stats = await SendAsync(HttpMethod.Get, "_nodes/_local/stats/jvm,os", null, null, ct);
    string info = await SendAsync(HttpMethod.Get, "_nodes/_local/os", null, null, ct);
    return ParseSystemInfo(root, stats, info);
  }

  /// <summary>Reads the version from <c>/</c>, heap and memory from <c>_nodes/_local/stats</c>, processors from <c>_nodes/_local/os</c>.</summary>
  public static EngineSystemInfo ParseSystemInfo(string root, string stats, string info)
  {
    ArgumentNullException.ThrowIfNull(root);
    ArgumentNullException.ThrowIfNull(stats);
    ArgumentNullException.ThrowIfNull(info);

    JsonNode? version = JsonNode.Parse(root)?["version"]?["number"];
    JsonNode? node = FirstNode(stats);
    JsonNode? osNode = FirstNode(info);
    return new EngineSystemInfo(
      version?.GetValue<string>() ?? "unknown",
      osNode?["os"]?["available_processors"]?.GetValue<int>() ?? 0,
      node?["os"]?["mem"]?["total_in_bytes"]?.GetValue<long>() ?? 0,
      node?["jvm"]?["mem"]?["heap_used_in_bytes"]?.GetValue<long>() ?? 0,
      node?["jvm"]?["mem"]?["heap_max_in_bytes"]?.GetValue<long>() ?? 0);
  }

  public async Task<string> SettingsNoteAsync(CancellationToken ct)
  {
    string body = await SendAsync(HttpMethod.Get, BenchUrls.Build("_cluster/settings", BenchUrls.Param("include_defaults", "true"), BenchUrls.Param("flat_settings", "true")), null, null, ct);
    return ConcurrentSearchNote(body);
  }

  /// <summary>The cluster's concurrent segment search settings (from any level), e.g. <c>search.concurrent_segment_search.mode=auto</c>.</summary>
  public static string ConcurrentSearchNote(string clusterSettings)
  {
    ArgumentNullException.ThrowIfNull(clusterSettings);
    JsonNode? root = JsonNode.Parse(clusterSettings);
    List<string> found = [];
    foreach (string level in new[] { "transient", "persistent", "defaults" })
    {
      if (root?[level] is not JsonObject settings)
      {
        continue;
      }

      foreach (KeyValuePair<string, JsonNode?> setting in settings)
      {
        if (setting.Key.Contains("concurrent_segment_search", StringComparison.Ordinal) && !found.Any(f => f.StartsWith(setting.Key + "=", StringComparison.Ordinal)))
        {
          found.Add(setting.Key + "=" + setting.Value?.ToJsonString().Trim('"'));
        }
      }
    }

    return found.Count == 0 ? "concurrent segment search: not reported" : string.Join(", ", found.Order(StringComparer.Ordinal));
  }

  public async Task<string?> ReadMetaAsync(CancellationToken ct)
  {
    string url = BenchUrls.Build(_indexPath + "/_doc/" + Uri.EscapeDataString(BenchFields.MetaDocId), BenchUrls.Param("routing", BenchFields.MetaDocId));
    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      if (response.StatusCode == HttpStatusCode.NotFound)
      {
        return null;
      }

      await EnsureSuccessAsync(response, url, ct);
      return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["_source"]?[BenchFields.Meta]?.GetValue<string>();
    }
  }

  public async Task WriteMetaAsync(string json, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(json);
    Dictionary<string, object> document = new()
    {
      { OpenSearchFields.IdField, BenchFields.MetaDocId },
      { BenchFields.DocType, BenchFields.MetaDocType },
      { BenchFields.Meta, json },
    };
    await IndexAsync([document], ct);
    await CommitAsync(ct);
  }

  private static JsonNode? FirstNode(string body) =>
    JsonNode.Parse(body)?["nodes"] is JsonObject nodes && nodes.Count > 0 ? nodes.First().Value : null;

  private async Task<string> SendAsync(HttpMethod method, string url, string? body, string? contentType, CancellationToken ct)
  {
    using (HttpRequestMessage request = new(method, url))
    {
      if (body is not null)
      {
        request.Content = new StringContent(body, Encoding.UTF8, contentType ?? "application/json");
      }

      using (HttpResponseMessage response = await _httpClient.SendAsync(request, ct))
      {
        await EnsureSuccessAsync(response, url, ct);
        return await response.Content.ReadAsStringAsync(ct);
      }
    }
  }

  private static async Task EnsureSuccessAsync(HttpResponseMessage response, string url, CancellationToken ct)
  {
    if (response.IsSuccessStatusCode)
    {
      return;
    }

    string body = await response.Content.ReadAsStringAsync(ct);
    throw new HttpRequestException(
      "OpenSearch returned " + (int)response.StatusCode + " for " + (url.Length > 200 ? url[..200] : url) + ": " + (body.Length > 1000 ? body[..1000] : body),
      null,
      response.StatusCode);
  }
}