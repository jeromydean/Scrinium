using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The OpenSearch implementation of <see cref="ISearchClusterReader"/> (ADMIN-1) over plain REST. The
/// <see cref="HttpClient.BaseAddress"/> must point at the node.
/// </summary>
public sealed class OpenSearchClusterReader : ISearchClusterReader
{
  /// <summary>The name of the bundle-count aggregation.</summary>
  public const string BundlesAggregation = "bundles";

  /// <summary>The setting of the low disk watermark.</summary>
  public const string LowWatermarkSetting = "cluster.routing.allocation.disk.watermark.low";

  /// <summary>The setting of the high disk watermark.</summary>
  public const string HighWatermarkSetting = "cluster.routing.allocation.disk.watermark.high";

  /// <summary>The setting of the flood-stage disk watermark.</summary>
  public const string FloodStageWatermarkSetting = "cluster.routing.allocation.disk.watermark.flood_stage";

  // Where settings come from, strongest first.
  private static readonly string[] SettingLevels = ["transient", "persistent", "defaults"];

  private readonly HttpClient _httpClient;
  private readonly string _alias;

  /// <summary>Creates the reader for the indexes of one alias.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="alias"/> is blank.</exception>
  public OpenSearchClusterReader(HttpClient httpClient, string alias)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(alias);
    _httpClient = httpClient;
    _alias = alias;
  }

  /// <inheritdoc />
  public async Task<SearchIndexStats?> GetIndexStatsAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    string path = Uri.EscapeDataString(index);
    JsonObject countBody = new()
    {
      ["size"] = 0,
      ["track_total_hits"] = true,

      // The bundles' own entries (SEARCH-24) aren't sheets.
      ["query"] = new JsonObject { ["term"] = new JsonObject { [OpenSearchFields.EntryKindField] = OpenSearchFields.EntryKindSheet } },
      ["aggs"] = new JsonObject { [BundlesAggregation] = new JsonObject { ["cardinality"] = new JsonObject { ["field"] = OpenSearchFields.BundleIdField, ["precision_threshold"] = SearchHealth.ExactBundleCountUpTo } } },
    };
    (HttpStatusCode status, string counts) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Post, path + "/_search", countBody, ct, HttpStatusCode.NotFound);
    if (status == HttpStatusCode.NotFound)
    {
      return null;
    }

    (_, string store) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, path + "/_stats/store", null, ct);
    return ParseIndexStats(counts, store);
  }

  /// <inheritdoc />
  public async Task<SearchClusterView> GetClusterAsync(CancellationToken ct = default)
  {
    (_, string health) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, "_cluster/health", null, ct);
    (_, string nodes) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, "_nodes/stats/jvm,fs", null, ct);
    (HttpStatusCode shardsStatus, string shards) = await OpenSearchHttp.SendAsync(
      _httpClient,
      HttpMethod.Get,
      "_cat/shards/" + Uri.EscapeDataString(_alias) + "*?format=json&h=index,shard,prirep,state,node",
      null,
      ct,
      HttpStatusCode.NotFound);

    List<SearchShard> parsedShards = shardsStatus == HttpStatusCode.NotFound ? [] : ParseShards(shards);
    for (int i = 0; i < parsedShards.Count; i++)
    {
      SearchShard shard = parsedShards[i];
      if (shard.Node is null)
      {
        parsedShards[i] = shard with { UnassignedReason = await ExplainAsync(shard, ct) };
      }
    }

    (string name, IndexHealth clusterHealth) = ParseClusterHealth(health);
    return new SearchClusterView(name, clusterHealth, ParseNodes(nodes), parsedShards);
  }

  /// <inheritdoc />
  public async Task<DiskWatermarks> GetDiskWatermarksAsync(CancellationToken ct = default)
  {
    (_, string settings) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, "_cluster/settings?include_defaults=true&flat_settings=true", null, ct);
    return ParseDiskWatermarks(settings);
  }

  /// <summary>
  /// Reads the disk watermarks from <c>_cluster/settings?include_defaults=true&amp;flat_settings=true</c>: transient over
  /// persistent over defaults, and OpenSearch's own defaults for a value that is missing or can't be read.
  /// </summary>
  /// <exception cref="JsonException">The answer isn't JSON.</exception>
  public static DiskWatermarks ParseDiskWatermarks(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      JsonElement root = doc.RootElement;
      return new DiskWatermarks(
        Watermark(root, LowWatermarkSetting) ?? DiskWatermarks.Default.Low,
        Watermark(root, HighWatermarkSetting) ?? DiskWatermarks.Default.High,
        Watermark(root, FloodStageWatermarkSetting) ?? DiskWatermarks.Default.FloodStage);
    }
  }

  /// <summary>Reads the counting <c>_search</c> and the <c>_stats/store</c> answers.</summary>
  /// <exception cref="JsonException">An answer isn't JSON.</exception>
  public static SearchIndexStats ParseIndexStats(string searchJson, string storeJson)
  {
    ArgumentNullException.ThrowIfNull(searchJson);
    ArgumentNullException.ThrowIfNull(storeJson);
    long sheets = 0;
    long bundles = 0;
    using (JsonDocument doc = JsonDocument.Parse(searchJson))
    {
      JsonElement root = doc.RootElement;
      if (root.TryGetProperty("hits", out JsonElement hits) && hits.TryGetProperty("total", out JsonElement total) && total.TryGetProperty("value", out JsonElement value))
      {
        sheets = value.GetInt64();
      }

      if (root.TryGetProperty("aggregations", out JsonElement aggs) && aggs.TryGetProperty(BundlesAggregation, out JsonElement agg) && agg.TryGetProperty("value", out JsonElement count))
      {
        bundles = count.GetInt64();
      }
    }

    long size = 0;
    using (JsonDocument doc = JsonDocument.Parse(storeJson))
    {
      if (doc.RootElement.TryGetProperty("_all", out JsonElement all)
        && all.TryGetProperty("total", out JsonElement total)
        && total.TryGetProperty("store", out JsonElement store)
        && store.TryGetProperty("size_in_bytes", out JsonElement bytes))
      {
        size = bytes.GetInt64();
      }
    }

    return new SearchIndexStats(sheets, bundles, size);
  }

  /// <summary>Reads <c>_cluster/health</c>: the cluster's name and colour.</summary>
  /// <exception cref="JsonException">The answer isn't JSON.</exception>
  public static (string Name, IndexHealth Health) ParseClusterHealth(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      JsonElement root = doc.RootElement;
      string name = root.TryGetProperty("cluster_name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
      IndexHealth health = OpenSearchIndexAdmin.ParseHealth(root.TryGetProperty("status", out JsonElement s) ? s.GetString() : null);
      return (name, health);
    }
  }

  /// <summary>Reads <c>_nodes/stats/jvm,fs</c>, ordered by name.</summary>
  /// <exception cref="JsonException">The answer isn't JSON.</exception>
  public static IReadOnlyList<SearchNode> ParseNodes(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    List<SearchNode> nodes = [];
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      if (!doc.RootElement.TryGetProperty("nodes", out JsonElement all) || all.ValueKind != JsonValueKind.Object)
      {
        return nodes;
      }

      foreach (JsonProperty entry in all.EnumerateObject())
      {
        JsonElement node = entry.Value;
        string name = node.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? entry.Name : entry.Name;
        List<string> roles = node.TryGetProperty("roles", out JsonElement r) && r.ValueKind == JsonValueKind.Array
          ? r.EnumerateArray().Select(e => e.GetString()).OfType<string>().ToList()
          : [];
        int heap = node.TryGetProperty("jvm", out JsonElement jvm) && jvm.TryGetProperty("mem", out JsonElement mem) && mem.TryGetProperty("heap_used_percent", out JsonElement h)
          ? h.GetInt32()
          : 0;
        long totalBytes = 0;
        long freeBytes = 0;
        if (node.TryGetProperty("fs", out JsonElement fs) && fs.TryGetProperty("total", out JsonElement fsTotal))
        {
          totalBytes = fsTotal.TryGetProperty("total_in_bytes", out JsonElement t) ? t.GetInt64() : 0;
          freeBytes = fsTotal.TryGetProperty("available_in_bytes", out JsonElement a) ? a.GetInt64() : 0;
        }

        nodes.Add(new SearchNode(name, roles, heap, Math.Max(0, totalBytes - freeBytes), freeBytes));
      }
    }

    return nodes.OrderBy(n => n.Name, StringComparer.Ordinal).ToList();
  }

  /// <summary>Reads <c>_cat/shards?format=json</c>, ordered by index, shard and primary first.</summary>
  /// <exception cref="JsonException">The answer isn't JSON.</exception>
  public static List<SearchShard> ParseShards(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    List<SearchShard> shards = [];
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      if (doc.RootElement.ValueKind != JsonValueKind.Array)
      {
        return shards;
      }

      foreach (JsonElement row in doc.RootElement.EnumerateArray())
      {
        string index = Text(row, "index") ?? string.Empty;
        int shard = int.TryParse(Text(row, "shard"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0;
        string? node = Text(row, "node");
        shards.Add(new SearchShard(index, shard, Text(row, "prirep") == "p", Text(row, "state") ?? string.Empty, string.IsNullOrEmpty(node) ? null : node, null));
      }
    }

    return shards.OrderBy(s => s.Index, StringComparer.Ordinal).ThenBy(s => s.Shard).ThenByDescending(s => s.Primary).ToList();
  }

  private static DiskWatermark? Watermark(JsonElement root, string setting)
  {
    foreach (string level in SettingLevels)
    {
      if (root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(level, out JsonElement settings)
        && settings.ValueKind == JsonValueKind.Object
        && settings.TryGetProperty(setting, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
        && DiskWatermark.Parse(value.GetString()) is { } watermark)
      {
        return watermark;
      }
    }

    return null;
  }

  private static string? Text(JsonElement row, string name) =>
    row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

  private async Task<string> ExplainAsync(SearchShard shard, CancellationToken ct)
  {
    JsonObject body = new() { ["index"] = shard.Index, ["shard"] = shard.Shard, ["primary"] = shard.Primary };
    try
    {
      (_, string answer) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Post, "_cluster/allocation/explain", body, ct);
      return AllocationExplanations.Describe(answer);
    }
    catch (HttpRequestException ex)
    {
      return AllocationExplanations.Unknown + " (" + ex.Message + ")";
    }
  }
}