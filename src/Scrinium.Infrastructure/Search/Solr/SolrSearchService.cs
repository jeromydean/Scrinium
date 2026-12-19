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

  private const string SheetDocTypeFilter = SolrQuery.DocTypeField + ":" + SheetDocType;

  // Ties (equal scores, e.g. a blank query) are broken by bundle and position, so pages never overlap.
  private const string SearchSort = "score desc," + SolrQuery.RootIdField + " asc," + SolrQuery.SequenceNumberField + " asc";

  private const string SearchFieldList = SolrQuery.IdField + "," + SolrQuery.RootIdField + "," + SolrQuery.SequenceNumberField + "," + SolrQuery.DocNumberField;

  private const string RootNumberFieldList = SolrQuery.IdField + "," + SolrQuery.DocNumberField;

  private readonly HttpClient _httpClient;

  public SolrSearchService(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<SheetSearchResult> SearchSheetsAsync(string query, IEnumerable<string> tokens, int offset, int limit, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(offset);
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

    string? accessFilter = SolrQuery.BuildRootAccessFilter(tokens);
    if (accessFilter is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return SheetSearchResult.Empty;
    }

    // Every sheet's page text is searchable; all words must match. There are no copy fields into
    // _text_ (the _default configset ships that copyField commented out).
    string url = SolrQuery.BuildSelectUrl(
      SolrQuery.BuildFieldQuery(SolrQuery.PageTextField, query),
      [SheetDocTypeFilter, accessFilter],
      offset,
      limit,
      SearchSort,
      SearchFieldList);

    (long total, List<SheetDocument> docs) = await SelectAsync(url, ct);

    Dictionary<Identity, long?> rootNumbers = docs
      .Where(d => d.IsRoot)
      .DistinctBy(d => d.Id)
      .ToDictionary(d => d.Id, d => d.DocumentNumber);

    await AddRootNumbersAsync(docs.Select(d => d.RootId).Where(id => !rootNumbers.ContainsKey(id)), rootNumbers, ct);

    List<SheetSearchHit> hits = docs
      .Select(d => new SheetSearchHit(d.Id, d.RootId, d.SequenceNumber, rootNumbers.GetValueOrDefault(d.RootId)))
      .ToList();
    return new SheetSearchResult(total, hits);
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
      if (sheet.DocumentNumber is long documentNumber)
      {
        document.Add(SolrQuery.DocNumberField, documentNumber);
      }

      document.Add(SolrQuery.AccessTokensField, sheet.AllowedAccessTokens.ToArray());
    }

    if (sheet.PageText is not null)
    {
      // Null means "not extracted yet": leave the field out rather than index an empty page.
      document.Add(SolrQuery.PageTextField, sheet.PageText);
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

  // A child's document has no number: look up its root's in one request for the whole page. No access
  // filter is needed, because a child is only visible when its root is.
  private async Task AddRootNumbersAsync(IEnumerable<Identity> rootIds, Dictionary<Identity, long?> rootNumbers, CancellationToken ct)
  {
    List<string> ids = rootIds.Select(id => id.Value.ToString()).Distinct(StringComparer.Ordinal).ToList();
    string? idQuery = SolrQuery.BuildIdQuery(ids);
    if (idQuery is null)
    {
      return;
    }

    string url = SolrQuery.BuildSelectUrl(idQuery, [SheetDocTypeFilter], 0, ids.Count, fieldList: RootNumberFieldList);
    (_, List<SheetDocument> roots) = await SelectAsync(url, ct);
    foreach (SheetDocument root in roots)
    {
      rootNumbers[root.Id] = root.DocumentNumber;
    }
  }

  private async Task<(long Total, List<SheetDocument> Docs)> SelectAsync(string url, CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (!doc.RootElement.TryGetProperty("response", out JsonElement responseElement))
        {
          return (0, []);
        }

        long total = responseElement.TryGetProperty("numFound", out JsonElement numFound) && numFound.ValueKind == JsonValueKind.Number
          ? numFound.GetInt64()
          : 0;
        List<SheetDocument> docs = responseElement.TryGetProperty("docs", out JsonElement docsElement)
          ? docsElement.EnumerateArray().Select(ParseDocument).ToList()
          : [];
        return (total, docs);
      }
    }
  }

  private static SheetDocument ParseDocument(JsonElement element)
  {
    Identity id = new(Guid.Parse(ReadString(element, SolrQuery.IdField) ?? string.Empty));
    string? rootIdText = ReadString(element, SolrQuery.RootIdField);
    Identity rootId = rootIdText is null ? id : new Identity(Guid.Parse(rootIdText));
    int sequenceNumber = (int)(ReadInt64(element, SolrQuery.SequenceNumberField) ?? 0);
    return new SheetDocument(id, rootId, sequenceNumber, ReadInt64(element, SolrQuery.DocNumberField));
  }

  /// <summary>The fields of a sheet document that searches read.</summary>
  private sealed record SheetDocument(Identity Id, Identity RootId, int SequenceNumber, long? DocumentNumber)
  {
    public bool IsRoot => Id == RootId;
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