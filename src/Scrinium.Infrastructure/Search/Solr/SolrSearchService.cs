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
/// <remarks>
/// One Solr document per sheet, holding only that sheet's fields. Root sheets also hold their ACL
/// tokens, and every sheet holds <c>root_id</c> (a root's is its own id), so a join from roots to
/// <c>root_id</c> filters sheets by their root's ACL. The join needs a root and its children in the
/// same core or shard.
/// </remarks>
public sealed class SolrSearchService : ISearchService
{
  /// <summary><c>doc_type</c> value for sheets.</summary>
  public const string SheetDocType = "sheet";

  private const string UpdateUrl = "update?commit=true";

  private readonly HttpClient _httpClient;

  public SolrSearchService(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<IReadOnlyList<SheetSearchHit>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    string? accessFilter = SolrQuery.BuildRootAccessFilter(tokens);
    if (accessFilter is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return [];
    }

    // Sheets have no text fields yet (OCR is pending); search the schemaless catch-all field.
    string url = SolrQuery.BuildSelectUrl(
      SolrQuery.BuildFieldQuery("_text_", query),
      [$"{SolrQuery.DocTypeField}:{SheetDocType}", accessFilter]);

    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (doc.RootElement.TryGetProperty("response", out JsonElement responseElement) &&
            responseElement.TryGetProperty("docs", out JsonElement docsElement))
        {
          return docsElement.EnumerateArray().Select(ParseHit).ToList();
        }
      }
    }

    return [];
  }

  public async Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);

    Dictionary<string, object> document = new()
    {
      { "id", sheet.Id.Value.ToString() },
      { SolrQuery.DocTypeField, SheetDocType },
      { SolrQuery.RootIdField, sheet.RootId.Value.ToString() },
      { "is_root", sheet.IsRoot },
      { "sequence_number", sheet.SequenceNumber },
      { "source_file_id", sheet.SourceFileId.Value.ToString() },
      { "source_index", sheet.SourceIndex },
    };

    if (sheet.IsRoot)
    {
      // Only roots carry tokens; children are filtered through their root (see the class remarks).
      document.Add("name", sheet.Name ?? string.Empty);
      document.Add(SolrQuery.AccessTokensField, sheet.AllowedAccessTokens.ToArray());
    }

    await PostUpdateAsync(new object[] { document }, ct);
  }

  public async Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheetId);
    await PostUpdateAsync(new { delete = new { id = sheetId.Value.ToString() } }, ct);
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

  private static SheetSearchHit ParseHit(JsonElement element)
  {
    Identity id = new(Guid.Parse(ReadString(element, "id") ?? string.Empty));
    Identity rootId = new(Guid.Parse(ReadString(element, SolrQuery.RootIdField) ?? string.Empty));
    int sequenceNumber = (int)(ReadInt64(element, "sequence_number") ?? 0);
    return new SheetSearchHit(id, rootId, sequenceNumber);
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