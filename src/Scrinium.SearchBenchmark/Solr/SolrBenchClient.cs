using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Scrinium.SearchBenchmark.Solr;

/// <summary>
/// The benchmark's calls to Solr. The <see cref="HttpClient.BaseAddress"/> is Solr's root, ending in
/// <c>/solr/</c>; core calls go under the core's name.
/// </summary>
public sealed class SolrBenchClient : Engines.IBenchIndexWriter
{
  private static readonly MediaTypeHeaderValue Json = new("application/json");
  private static readonly MediaTypeHeaderValue Form = new("application/x-www-form-urlencoded");

  private readonly HttpClient _httpClient;
  private readonly TimeProvider _time;

  /// <summary>Creates the client.</summary>
  /// <param name="httpClient">A client whose base address is Solr's root (<c>…/solr/</c>).</param>
  /// <param name="core">The core's name.</param>
  /// <param name="time">The clock round trips are timed with.</param>
  public SolrBenchClient(HttpClient httpClient, string core, TimeProvider time)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(core);
    ArgumentNullException.ThrowIfNull(time);
    _httpClient = httpClient;
    _time = time;
    Core = core;
  }

  /// <summary>The core's name.</summary>
  public string Core { get; }

  /// <summary>Adds or replaces documents, without a commit.</summary>
  public async Task IndexAsync(IReadOnlyCollection<Dictionary<string, object>> documents, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(documents);
    if (documents.Count == 0)
    {
      return;
    }

    await PostAsync(BenchUrls.InCore(Core, "update"), JsonSerializer.SerializeToUtf8Bytes(documents), ct);
  }

  /// <summary>Hard-commits and opens a new searcher.</summary>
  public Task CommitAsync(CancellationToken ct) =>
    PostAsync(BenchUrls.InCore(Core, "update"), JsonSerializer.SerializeToUtf8Bytes(new { commit = new { } }), ct);

  /// <summary>Deletes every document and commits.</summary>
  public async Task DeleteAllAsync(CancellationToken ct)
  {
    await PostAsync(BenchUrls.InCore(Core, "update"), JsonSerializer.SerializeToUtf8Bytes(new { delete = new { query = "*:*" } }), ct);
    await CommitAsync(ct);
  }

  /// <summary>Runs a search (a relative <c>select?…</c> URL) and times it.</summary>
  /// <param name="selectUrl">The URL from <c>BenchRequests.SelectUrl</c>.</param>
  /// <param name="readBundleIds">Whether to read the returned documents' bundle ids.</param>
  /// <param name="ct">The cancellation token.</param>
  public async Task<SelectResult> SelectAsync(string selectUrl, bool readBundleIds, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(selectUrl);

    // Sent as a form POST: a filter listing many containers (B, F) passes the URL length limit of GET.
    int query = selectUrl.IndexOf('?', StringComparison.Ordinal);
    string path = query < 0 ? selectUrl : selectUrl[..query];
    byte[] form = Encoding.UTF8.GetBytes(query < 0 ? string.Empty : selectUrl[(query + 1)..]);
    long started = _time.GetTimestamp();
    string body = await PostAsync(BenchUrls.InCore(Core, path), form, Form, ct);
    double roundTrip = _time.GetElapsedTime(started).TotalMilliseconds;
    return ParseSelect(body, roundTrip, readBundleIds);
  }

  /// <summary>Reads a select response.</summary>
  /// <exception cref="InvalidOperationException">The response lacks the expected parts.</exception>
  public static SelectResult ParseSelect(string body, double roundTripMs, bool readBundleIds)
  {
    ArgumentNullException.ThrowIfNull(body);
    using (JsonDocument document = JsonDocument.Parse(body))
    {
      JsonElement root = document.RootElement;
      int qTime = root.GetProperty("responseHeader").GetProperty("QTime").GetInt32();
      JsonElement response = root.GetProperty("response");
      long numFound = response.GetProperty("numFound").GetInt64();
      List<string> bundleIds = [];
      if (readBundleIds)
      {
        foreach (JsonElement doc in response.GetProperty("docs").EnumerateArray())
        {
          bundleIds.Add(doc.GetProperty("bundle_id").GetString() ?? throw new InvalidOperationException("A document has a null bundle_id."));
        }
      }

      return new SelectResult(qTime, numFound, roundTripMs, bundleIds);
    }
  }

  /// <summary>Reloads the core, which empties its caches.</summary>
  public async Task ReloadAsync(CancellationToken ct) =>
    await GetStringAsync(BenchUrls.Build("admin/cores", BenchUrls.Param("action", "RELOAD"), BenchUrls.Param("core", Core), BenchUrls.Param("wt", "json")), ct);

  /// <summary>The core's index facts, or <c>null</c> when the core doesn't exist.</summary>
  public async Task<CoreStatus?> StatusAsync(CancellationToken ct)
  {
    string body = await GetStringAsync(BenchUrls.Build("admin/cores", BenchUrls.Param("action", "STATUS"), BenchUrls.Param("core", Core), BenchUrls.Param("wt", "json")), ct);
    using (JsonDocument document = JsonDocument.Parse(body))
    {
      if (!document.RootElement.TryGetProperty("status", out JsonElement status)
        || !status.TryGetProperty(Core, out JsonElement core)
        || !core.TryGetProperty("index", out JsonElement index))
      {
        return null;
      }

      return new CoreStatus(
        index.GetProperty("numDocs").GetInt64(),
        index.TryGetProperty("sizeInBytes", out JsonElement size) ? size.GetInt64() : 0,
        index.TryGetProperty("segmentCount", out JsonElement segments) ? segments.GetInt32() : 0);
    }
  }

  /// <summary>Solr's version, the JVM's processors and heap, and the machine's memory.</summary>
  public async Task<SolrSystemInfo> SystemInfoAsync(CancellationToken ct)
  {
    string body = await GetStringAsync(BenchUrls.Build("admin/info/system", BenchUrls.Param("wt", "json")), ct);
    return ParseSystemInfo(body);
  }

  /// <summary>Reads an <c>admin/info/system</c> response; missing parts read as 0 or "unknown".</summary>
  public static SolrSystemInfo ParseSystemInfo(string body)
  {
    ArgumentNullException.ThrowIfNull(body);
    using (JsonDocument document = JsonDocument.Parse(body))
    {
      JsonElement root = document.RootElement;
      string version = Path(root, "lucene", "solr-spec-version")?.GetString() ?? "unknown";
      int processors = Path(root, "jvm", "processors")?.GetInt32() ?? 0;
      long physical = Path(root, "system", "totalPhysicalMemorySize")?.GetInt64() ?? 0;
      long used = Path(root, "jvm", "memory", "raw", "used")?.GetInt64() ?? 0;
      long max = Path(root, "jvm", "memory", "raw", "max")?.GetInt64() ?? 0;
      return new SolrSystemInfo(version, processors, physical, used, max);
    }
  }

  /// <summary>Reads the meta document's JSON, or <c>null</c> when there is none.</summary>
  public async Task<string?> ReadMetaAsync(CancellationToken ct)
  {
    string body = await GetStringAsync(BenchUrls.InCore(Core, BenchUrls.Build("get", BenchUrls.Param("id", BenchFields.MetaDocId), BenchUrls.Param("wt", "json"))), ct);
    using (JsonDocument document = JsonDocument.Parse(body))
    {
      return document.RootElement.TryGetProperty("doc", out JsonElement doc)
        && doc.ValueKind == JsonValueKind.Object
        && doc.TryGetProperty(BenchFields.Meta, out JsonElement meta)
        ? meta.GetString()
        : null;
    }
  }

  /// <summary>Writes the meta document and commits.</summary>
  public async Task WriteMetaAsync(string json, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(json);
    Dictionary<string, object> document = new()
    {
      { "id", BenchFields.MetaDocId },
      { "doc_type", BenchFields.MetaDocType },
      { BenchFields.Meta, json },
    };
    await IndexAsync([document], ct);
    await CommitAsync(ct);
  }

  private static JsonElement? Path(JsonElement element, params string[] names)
  {
    JsonElement current = element;
    foreach (string name in names)
    {
      if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
      {
        return null;
      }
    }

    return current.ValueKind == JsonValueKind.Number || current.ValueKind == JsonValueKind.String ? current : null;
  }

  private async Task PostAsync(string url, byte[] json, CancellationToken ct) => await PostAsync(url, json, Json, ct);

  private async Task<string> PostAsync(string url, byte[] body, MediaTypeHeaderValue contentType, CancellationToken ct)
  {
    using (ByteArrayContent content = new(body))
    {
      content.Headers.ContentType = contentType;
      using (HttpResponseMessage response = await _httpClient.PostAsync(url, content, ct))
      {
        await EnsureSuccessAsync(response, url, ct);
        return await response.Content.ReadAsStringAsync(ct);
      }
    }
  }

  private async Task<string> GetStringAsync(string url, CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      await EnsureSuccessAsync(response, url, ct);
      return await response.Content.ReadAsStringAsync(ct);
    }
  }

  private static async Task EnsureSuccessAsync(HttpResponseMessage response, string url, CancellationToken ct)
  {
    if (response.IsSuccessStatusCode)
    {
      return;
    }

    string body = await response.Content.ReadAsStringAsync(ct);
    string shortUrl = url.Length > 200 ? url[..200] + "…" : url;
    StringBuilder message = new();
    message.Append("Solr returned ").Append(((int)response.StatusCode).ToString(CultureInfo.InvariantCulture))
      .Append(" for ").Append(shortUrl).Append(": ").Append(body.Length > 1000 ? body[..1000] : body);
    throw new HttpRequestException(message.ToString(), null, response.StatusCode);
  }
}