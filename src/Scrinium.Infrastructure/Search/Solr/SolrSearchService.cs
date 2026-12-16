using System.Text;
using System.Text.Json;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Solr implementation of <see cref="ISearchService"/>. The <see cref="HttpClient.BaseAddress"/>
/// must point at a core and end with <c>/</c>, e.g. <c>http://localhost:8983/solr/scrinium/</c>
/// (use <see cref="Http.BaseAddress.Create"/>).
/// </summary>
public sealed class SolrSearchService : ISearchService
{
  /// <summary><c>doc_type</c> value for sheets.</summary>
  public const string SheetDocType = "sheet";

  /// <summary><c>doc_type</c> value for bundles.</summary>
  public const string BundleDocType = "bundle";

  private const string UpdateUrl = "update?commit=true";

  private readonly HttpClient _httpClient;

  public SolrSearchService(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    // Sheets have no text fields yet (OCR is pending); search the schemaless catch-all field.
    IReadOnlyList<JsonElement> docs = await SelectAsync("_text_", query, SheetDocType, tokens, ct);
    return docs.Select(ParseSheet).ToList();
  }

  public async Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    IReadOnlyList<JsonElement> docs = await SelectAsync("name", query, BundleDocType, tokens, ct);
    return docs.Select(ParseBundle).ToList();
  }

  public async Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);

    Dictionary<string, object> document = new()
    {
      { "id", sheet.Id.Value.ToString() },
      { SolrQuery.DocTypeField, SheetDocType },
      { "bundle_id", sheet.BundleId.Value.ToString() },
      { "sequence_number", sheet.SequenceNumber },
      { "size_bytes", sheet.SizeBytes },
      { "blob_key", sheet.BlobKey ?? string.Empty },
      { SolrQuery.AccessTokensField, sheet.AllowedAccessTokens.ToArray() },
    };

    await PostUpdateAsync(new object[] { document }, ct);
  }

  public async Task IndexBundleAsync(Bundle bundle, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundle);

    Dictionary<string, object> document = new()
    {
      { "id", bundle.Id.Value.ToString() },
      { SolrQuery.DocTypeField, BundleDocType },
      { "name", bundle.Name },
      { SolrQuery.AccessTokensField, bundle.AllowedAccessTokens.ToArray() },
    };

    await PostUpdateAsync(new object[] { document }, ct);
  }

  public async Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    await PostUpdateAsync(new { delete = new { id = sheetId.Value.ToString() } }, ct);
  }

  private async Task<IReadOnlyList<JsonElement>> SelectAsync(string field, string query, string docType, IEnumerable<string> tokens, CancellationToken ct)
  {
    string? accessFilter = SolrQuery.BuildAccessFilter(tokens);
    if (accessFilter is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return [];
    }

    string url = SolrQuery.BuildSelectUrl(
      SolrQuery.BuildFieldQuery(field, query),
      [$"{SolrQuery.DocTypeField}:{docType}", accessFilter]);

    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (doc.RootElement.TryGetProperty("response", out JsonElement responseElement) &&
            responseElement.TryGetProperty("docs", out JsonElement docsElement))
        {
          // Clone so the elements outlive the JsonDocument.
          return docsElement.EnumerateArray().Select(e => e.Clone()).ToList();
        }
      }
    }

    return [];
  }

  private async Task PostUpdateAsync(object body, CancellationToken ct)
  {
    string json = JsonSerializer.Serialize(body);
    using (StringContent content = new(json, Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(UpdateUrl, content, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private static Sheet ParseSheet(JsonElement element)
  {
    Identity id = new(Guid.Parse(ReadString(element, "id") ?? string.Empty));
    Identity bundleId = new(Guid.Parse(ReadString(element, "bundle_id") ?? string.Empty));
    int sequenceNumber = (int)(ReadInt64(element, "sequence_number") ?? 0);
    long sizeBytes = ReadInt64(element, "size_bytes") ?? 0;

    Sheet sheet = new(id, bundleId, sequenceNumber, sizeBytes);
    string? blobKey = ReadString(element, "blob_key");
    if (!string.IsNullOrEmpty(blobKey))
    {
      sheet.SetBlobKey(blobKey);
    }

    return sheet;
  }

  private static Bundle ParseBundle(JsonElement element)
  {
    Identity id = new(Guid.Parse(ReadString(element, "id") ?? string.Empty));
    string name = ReadString(element, "name") ?? string.Empty;

    // Note: CreatedAt and UpdatedAt are not currently indexed/retrieved in this simplified version
    return new Bundle(id, name);
  }

  // Schemaless Solr may store single values as multi-valued fields, so accept either shape.
  private static JsonElement? ReadFirst(JsonElement element, string property)
  {
    if (!element.TryGetProperty(property, out JsonElement value))
    {
      return null;
    }

    if (value.ValueKind == JsonValueKind.Array)
    {
      return value.GetArrayLength() > 0 ? value[0] : null;
    }

    return value;
  }

  private static string? ReadString(JsonElement element, string property)
  {
    JsonElement? value = ReadFirst(element, property);
    return value?.ValueKind == JsonValueKind.String ? value.Value.GetString() : value?.ToString();
  }

  private static long? ReadInt64(JsonElement element, string property)
  {
    JsonElement? value = ReadFirst(element, property);
    return value?.ValueKind == JsonValueKind.Number ? value.Value.GetInt64() : null;
  }
}