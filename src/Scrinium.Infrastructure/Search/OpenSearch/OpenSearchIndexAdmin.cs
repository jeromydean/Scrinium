using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The OpenSearch implementation of <see cref="ISearchIndexAdmin"/> (ADMIN-1) over plain REST. The
/// <see cref="HttpClient.BaseAddress"/> must point at the node.
/// </summary>
public sealed class OpenSearchIndexAdmin : ISearchIndexAdmin
{
  private readonly HttpClient _httpClient;
  private readonly string _alias;

  /// <summary>Creates the admin for one alias.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="alias"/> is blank.</exception>
  public OpenSearchIndexAdmin(HttpClient httpClient, string alias)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(alias);
    _httpClient = httpClient;
    _alias = alias;
  }

  /// <inheritdoc />
  public string AliasName => _alias;

  /// <inheritdoc />
  public Task<string?> GetLiveIndexAsync(CancellationToken ct = default) =>
    OpenSearchHttp.GetAliasTargetAsync(_httpClient, Uri.EscapeDataString(_alias), ct);

  /// <inheritdoc />
  public Task<bool> IndexExistsAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    return OpenSearchHttp.ExistsAsync(_httpClient, Uri.EscapeDataString(index), ct);
  }

  /// <inheritdoc />
  public async Task CreateIndexAsync(string index, int shards, int replicas, string refreshInterval, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Put, Uri.EscapeDataString(index), OpenSearchMapping.BuildCreateIndexBody(shards, replicas, refreshInterval), ct);
  }

  /// <inheritdoc />
  public async Task DeleteIndexAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    if (string.Equals(index, _alias, StringComparison.Ordinal))
    {
      throw new ArgumentException("Delete a concrete index, not the alias.", nameof(index));
    }

    await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Delete, Uri.EscapeDataString(index), null, ct, HttpStatusCode.NotFound);
  }

  /// <inheritdoc />
  public async Task<SearchIndexSettings?> GetSettingsAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    (HttpStatusCode status, string body) = await OpenSearchHttp.SendAsync(
      _httpClient, HttpMethod.Get, Uri.EscapeDataString(index) + "/_settings", null, ct, HttpStatusCode.NotFound);
    return status == HttpStatusCode.NotFound ? null : ParseSettings(body);
  }

  /// <inheritdoc />
  public async Task UpdateSettingsAsync(string index, int replicas, string refreshInterval, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    ArgumentOutOfRangeException.ThrowIfNegative(replicas);
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);
    await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Put, Uri.EscapeDataString(index) + "/_settings", BuildSettingsBody(replicas, refreshInterval), ct);
  }

  /// <inheritdoc />
  public async Task RefreshAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Post, Uri.EscapeDataString(index) + "/_refresh", null, ct);
  }

  /// <inheritdoc />
  public async Task<IndexHealth?> GetHealthAsync(string index, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    (HttpStatusCode status, string body) = await OpenSearchHttp.SendAsync(
      _httpClient, HttpMethod.Get, "_cat/indices/" + Uri.EscapeDataString(index) + "?format=json&h=health", null, ct, HttpStatusCode.NotFound);
    if (status == HttpStatusCode.NotFound)
    {
      return null;
    }

    using (JsonDocument doc = JsonDocument.Parse(body))
    {
      JsonElement first = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 ? doc.RootElement[0] : default;
      return first.ValueKind == JsonValueKind.Object && first.TryGetProperty("health", out JsonElement health) ? ParseHealth(health.GetString()) : null;
    }
  }

  /// <inheritdoc />
  public async Task<IndexHealth> WaitForHealthAsync(string index, IndexHealth atLeast, TimeSpan timeout, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    string url = "_cluster/health/" + Uri.EscapeDataString(index)
      + "?wait_for_status=" + Uri.EscapeDataString(HealthName(atLeast))
      + "&timeout=" + Uri.EscapeDataString(((long)Math.Max(1, timeout.TotalSeconds)).ToString(CultureInfo.InvariantCulture) + "s");

    // A timeout answers 408 with the health it has.
    (_, string body) = await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Get, url, null, ct, HttpStatusCode.RequestTimeout);
    using (JsonDocument doc = JsonDocument.Parse(body))
    {
      return doc.RootElement.TryGetProperty("status", out JsonElement status) ? ParseHealth(status.GetString()) : IndexHealth.Red;
    }
  }

  /// <inheritdoc />
  public async Task MoveAliasAsync(string? fromIndex, string toIndex, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(toIndex);
    await OpenSearchHttp.SendAsync(_httpClient, HttpMethod.Post, "_aliases", BuildMoveAliasBody(_alias, fromIndex, toIndex), ct);
  }

  /// <summary>The <c>_aliases</c> body that moves <paramref name="alias"/> from <paramref name="from"/> (if any) to <paramref name="to"/> in one step.</summary>
  public static JsonObject BuildMoveAliasBody(string alias, string? from, string to)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(alias);
    ArgumentException.ThrowIfNullOrWhiteSpace(to);
    JsonArray actions = new();
    if (from is not null && !string.Equals(from, to, StringComparison.Ordinal))
    {
      actions.Add(new JsonObject { ["remove"] = new JsonObject { ["index"] = from, ["alias"] = alias } });
    }

    actions.Add(new JsonObject { ["add"] = new JsonObject { ["index"] = to, ["alias"] = alias } });
    return new JsonObject { ["actions"] = actions };
  }

  /// <summary>The <c>_settings</c> body that sets replicas and the refresh interval.</summary>
  public static JsonObject BuildSettingsBody(int replicas, string refreshInterval) =>
    new()
    {
      ["index"] = new JsonObject
      {
        ["number_of_replicas"] = replicas.ToString(CultureInfo.InvariantCulture),
        ["refresh_interval"] = refreshInterval,
      },
    };

  /// <summary>Reads a <c>GET &lt;index&gt;/_settings</c> answer. A missing refresh interval is OpenSearch's default, 1s.</summary>
  /// <exception cref="JsonException">The answer isn't JSON.</exception>
  public static SearchIndexSettings? ParseSettings(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      if (doc.RootElement.ValueKind != JsonValueKind.Object)
      {
        return null;
      }

      foreach (JsonProperty index in doc.RootElement.EnumerateObject())
      {
        if (!index.Value.TryGetProperty("settings", out JsonElement settings) || !settings.TryGetProperty("index", out JsonElement values))
        {
          continue;
        }

        DateTime? createdAt = ReadLong(values, "creation_date") is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : null;
        return new SearchIndexSettings(
          index.Name,
          (int)(ReadLong(values, "number_of_shards") ?? 1),
          (int)(ReadLong(values, "number_of_replicas") ?? 0),
          values.TryGetProperty("refresh_interval", out JsonElement refresh) ? refresh.GetString() ?? "1s" : "1s",
          createdAt);
      }

      return null;
    }
  }

  /// <summary>Maps <c>green</c>, <c>yellow</c> and <c>red</c>; anything else is red.</summary>
  public static IndexHealth ParseHealth(string? health) =>
    health switch
    {
      "green" => IndexHealth.Green,
      "yellow" => IndexHealth.Yellow,
      _ => IndexHealth.Red,
    };

  private static string HealthName(IndexHealth health) =>
    health switch
    {
      IndexHealth.Green => "green",
      IndexHealth.Yellow => "yellow",
      _ => "red",
    };

  // OpenSearch writes index settings as strings.
  private static long? ReadLong(JsonElement values, string name)
  {
    if (!values.TryGetProperty(name, out JsonElement value))
    {
      return null;
    }

    return value.ValueKind switch
    {
      JsonValueKind.Number => value.GetInt64(),
      JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) => parsed,
      _ => null,
    };
  }
}