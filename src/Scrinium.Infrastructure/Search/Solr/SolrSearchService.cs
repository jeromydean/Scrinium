using System.Globalization;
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
/// One Solr document per sheet (<see cref="SolrSheetDocument"/>). Root sheets also hold their ACL
/// tokens, and every sheet holds <c>root_id</c> (a root's is its own id), so a join from roots to
/// <c>root_id</c> filters sheets by their root's ACL. The join and the collapse to one hit per bundle
/// need a root and its children in the same core or shard.
/// </remarks>
public sealed class SolrSearchService : ISearchService
{
  /// <summary><c>doc_type</c> value for sheets.</summary>
  public const string SheetDocType = SolrSheetDocument.SheetDocType;

  /// <summary>The tag of the collapse filter, so a future facet can count over every matching sheet.</summary>
  public const string BundleTag = "bundle";

  /// <summary>How many characters a snippet holds, roughly (<c>hl.fragsize</c>).</summary>
  public const int SnippetSize = 160;

  /// <summary>The fields a word of the query may match.</summary>
  public static IReadOnlyList<string> SearchFields { get; } =
  [
    SolrQuery.PageTextField,
    SolrQuery.FileNameField,
    SolrQuery.FileTitleField,
    SolrQuery.FileAuthorField,
    SolrQuery.FileSubjectField,
    SolrQuery.FileKeywordsField,
    SolrQuery.FileMetaTextField,
  ];

  // Changes become visible within a second without a commit per batch; the rebuild's reset commits on its own.
  private const string UpdateUrl = "update?commitWithin=1000";

  private const string SheetDocTypeFilter = SolrQuery.DocTypeField + ":" + SheetDocType;

  // One hit per bundle: its best-scoring matching sheet, the lowest page on a tie (so a blank query shows the root).
  private const string CollapseFilter = "{!collapse tag=" + BundleTag + " field=" + SolrQuery.RootIdField
    + " sort='score desc," + SolrQuery.SequenceNumberField + " asc'}";

  // Ties (equal scores, e.g. a blank query) are broken by bundle, so pages never overlap.
  private const string SearchSort = "score desc," + SolrQuery.RootIdField + " asc";

  private static readonly string SearchFieldList = string.Join(
    ",",
    SolrQuery.IdField,
    SolrQuery.RootIdField,
    SolrQuery.SequenceNumberField,
    SolrQuery.DocNumberField,
    SolrQuery.FileNameField,
    SolrQuery.ContentTypeField,
    SolrQuery.UploadedAtField);

  private static readonly KeyValuePair<string, string>[] HighlightParameters =
  [
    new("hl", "true"),
    new("hl.method", "unified"),
    new("hl.fl", SolrQuery.PageTextField),
    new("hl.snippets", "1"),
    new("hl.fragsize", SnippetSize.ToString(CultureInfo.InvariantCulture)),
    new("hl.tag.pre", SearchSnippet.MatchStart.ToString()),
    new("hl.tag.post", SearchSnippet.MatchEnd.ToString()),
  ];

  private readonly HttpClient _httpClient;

  public SolrSearchService(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task<SheetSearchResult> SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(request.Filters);
    ArgumentOutOfRangeException.ThrowIfNegative(request.Offset);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.Limit, 1);

    string? accessFilter = SolrQuery.BuildRootAccessFilter(tokens);
    if (accessFilter is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return SheetSearchResult.Empty;
    }

    List<string> filterQueries = [SheetDocTypeFilter, accessFilter, .. BuildFilterQueries(request.Filters), CollapseFilter];
    bool highlight = !string.IsNullOrWhiteSpace(request.Query);
    string url = SolrQuery.BuildSelectUrl(
      SolrQuery.BuildFieldsQueryWithNumber(SearchFields, SolrQuery.DocNumberField, request.Query),
      filterQueries,
      request.Offset,
      request.Limit,
      SearchSort,
      SearchFieldList,
      highlight ? HighlightParameters : null);

    return await SelectAsync(url, ct);
  }

  /// <summary>
  /// Builds one filter query per given filter, each tagged with its API parameter's name
  /// (<c>created</c> and <c>uploaded</c> for the date ranges), in a fixed order.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public static IReadOnlyList<string> BuildFilterQueries(SheetSearchFilters filters)
  {
    ArgumentNullException.ThrowIfNull(filters);

    (string Tag, string? Filter)[] candidates =
    [
      ("documentNumber", SolrQuery.BuildNumberFilter(SolrQuery.DocNumberField, filters.DocumentNumbers)),
      ("contentType", SolrQuery.BuildAnyOfFilter(SolrQuery.ContentTypeField, filters.ContentTypes)),
      ("fileName", BuildWordsFilter(SolrQuery.FileNameField, filters.FileName)),
      ("author", BuildWordsFilter(SolrQuery.FileAuthorField, filters.Author)),
      ("created", SolrQuery.BuildDayRangeFilter(SolrQuery.FileCreatedField, filters.CreatedFrom, filters.CreatedTo)),
      ("uploaded", SolrQuery.BuildDayRangeFilter(SolrQuery.UploadedAtField, filters.UploadedFrom, filters.UploadedTo)),
      ("uploadedBy", SolrQuery.BuildAnyOfFilter(SolrQuery.UploadedByField, filters.UploadedBy)),
      ("fileMeta", SolrQuery.BuildPairFilter(SolrQuery.FileMetaField, filters.FileMeta)),
    ];

    List<string> filterQueries = [];
    foreach ((string tag, string? filter) in candidates)
    {
      if (filter is not null)
      {
        filterQueries.Add(SolrQuery.Tag(tag, filter));
      }
    }

    return filterQueries;
  }

  public async Task UpdateSheetsAsync(IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(upserts);
    ArgumentNullException.ThrowIfNull(deletes);

    // The two requests may land in either order only because no sheet is in both.
    HashSet<Identity> upserted = upserts.Select(e => e.Sheet.Id).ToHashSet();
    if (deletes.Any(upserted.Contains))
    {
      throw new ArgumentException("A sheet cannot be both indexed and removed in one update.", nameof(deletes));
    }

    if (upserts.Count > 0)
    {
      List<Dictionary<string, object>> documents = upserts.Select(SolrSheetDocument.From).ToList();
      await PostUpdateAsync(documents, ct);
    }

    if (deletes.Count > 0)
    {
      List<string> ids = deletes.Select(id => id.Value.ToString()).ToList();
      await PostUpdateAsync(new { delete = ids }, ct);
    }
  }

  // Every word must match; a blank value means no filter.
  private static string? BuildWordsFilter(string field, string? words) =>
    string.IsNullOrWhiteSpace(words) ? null : SolrQuery.BuildFieldQuery(field, words);

  private async Task PostUpdateAsync(object body, CancellationToken ct)
  {
    string json = JsonSerializer.Serialize(body);
    using (StringContent content = new(json, Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(UpdateUrl, content, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private async Task<SheetSearchResult> SelectAsync(string url, CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (!doc.RootElement.TryGetProperty("response", out JsonElement responseElement))
        {
          return SheetSearchResult.Empty;
        }

        long total = responseElement.TryGetProperty("numFound", out JsonElement numFound) && numFound.ValueKind == JsonValueKind.Number
          ? numFound.GetInt64()
          : 0;
        JsonElement? highlighting = doc.RootElement.TryGetProperty("highlighting", out JsonElement hl) && hl.ValueKind == JsonValueKind.Object
          ? hl
          : null;
        List<SheetSearchHit> hits = responseElement.TryGetProperty("docs", out JsonElement docsElement)
          ? docsElement.EnumerateArray().Select(d => ParseHit(d, highlighting)).ToList()
          : [];
        return new SheetSearchResult(total, hits);
      }
    }
  }

  private static SheetSearchHit ParseHit(JsonElement element, JsonElement? highlighting)
  {
    string idText = ReadString(element, SolrQuery.IdField) ?? string.Empty;
    Identity id = new(Guid.Parse(idText));
    string? rootIdText = ReadString(element, SolrQuery.RootIdField);
    Identity rootId = rootIdText is null ? id : new Identity(Guid.Parse(rootIdText));
    int sequenceNumber = (int)(ReadInt64(element, SolrQuery.SequenceNumberField) ?? 0);
    string? uploadedAtText = ReadString(element, SolrQuery.UploadedAtField);
    DateTimeOffset? uploadedAt = DateTimeOffset.TryParse(uploadedAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
      ? parsed
      : null;

    return new SheetSearchHit(
      id,
      rootId,
      sequenceNumber,
      ReadInt64(element, SolrQuery.DocNumberField),
      ReadString(element, SolrQuery.FileNameField),
      ReadString(element, SolrQuery.ContentTypeField),
      uploadedAt,
      ReadSnippet(highlighting, idText));
  }

  // highlighting: { "<id>": { "page_text": ["…"] } }; an empty list means the page text didn't match.
  private static IReadOnlyList<SearchSnippetPart>? ReadSnippet(JsonElement? highlighting, string id)
  {
    if (highlighting is not JsonElement hl || !hl.TryGetProperty(id, out JsonElement fields))
    {
      return null;
    }

    string? snippet = ReadString(fields, SolrQuery.PageTextField);
    if (string.IsNullOrEmpty(snippet))
    {
      return null;
    }

    IReadOnlyList<SearchSnippetPart> parts = SearchSnippet.Parse(snippet);
    return parts.Count == 0 ? null : parts;
  }

  // Schemaless Solr may store single values as multi-valued fields, so accept either shape.
  private static JsonElement? ReadFirst(JsonElement element, string property)
  {
    if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out JsonElement value))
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