using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// OpenSearch implementation of <see cref="ISearchService"/> (SEARCH-12 spike; the API and Worker still
/// use <see cref="SolrSearchService"/>). The <see cref="HttpClient.BaseAddress"/> must point at the node
/// and end with <c>/</c>, e.g. <c>http://localhost:9200/</c> (use <see cref="Http.BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// <para>
/// The documents are Solr's (<see cref="SolrSheetDocument"/>, <see cref="SolrBundleDocument"/>), written
/// with <c>routing=bundleId</c> so a bundle's documents share a shard. Access is a <c>terms</c> filter on
/// each sheet's own <c>access_tokens</c> (D8), not a join: a sheet keeps the tokens it was indexed with
/// until it is indexed again, so an ACL change reaches search only after SEC-2 re-indexes the bundle's sheets.
/// </para>
/// <para>
/// One hit per bundle comes from <c>collapse</c> on <c>bundle_id</c>, which keeps each bundle's first
/// sheet in the sort <c>_score desc, bundle_id asc, position asc</c>: its best match, the lowest position
/// on a tie. Collapse doesn't change the hit count, so <see cref="SheetSearchResult.Total"/> is a
/// <c>cardinality</c> aggregation on <c>bundle_id</c>: exact up to about
/// <see cref="CardinalityPrecisionThreshold"/> bundles, approximate above (decided acceptable).
/// </para>
/// </remarks>
public sealed class OpenSearchSearchService : ISearchService
{
  /// <summary>The <c>precision_threshold</c> of the bundle count, OpenSearch's maximum.</summary>
  public const int CardinalityPrecisionThreshold = 40_000;

  private const string TotalAggregation = "bundles";

  private static readonly string[] SourceFields =
  [
    SolrQuery.SheetIdField,
    SolrQuery.BundleIdField,
    SolrQuery.PositionField,
    SolrQuery.DocNumberField,
    SolrQuery.FileNameField,
    SolrQuery.ContentTypeField,
    SolrQuery.UploadedAtField,
  ];

  private readonly HttpClient _httpClient;
  private readonly string _indexPath;

  /// <summary>Creates the service for one index.</summary>
  /// <param name="httpClient">A client whose base address is the node.</param>
  /// <param name="indexName">The index name.</param>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="indexName"/> is blank.</exception>
  public OpenSearchSearchService(HttpClient httpClient, string indexName)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
    _httpClient = httpClient;
    _indexPath = Uri.EscapeDataString(indexName) + "/";
  }

  public async Task<SheetSearchResult> SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(request.Filters);
    ArgumentOutOfRangeException.ThrowIfNegative(request.Offset);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.Limit, 1);

    JsonObject? body = BuildSearchBody(request, tokens);
    if (body is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return SheetSearchResult.Empty;
    }

    using (StringContent content = new(body.ToJsonString(), Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + "_search", content, ct))
    {
      response.EnsureSuccessStatusCode();
      return ParseSearchResponse(await response.Content.ReadAsStringAsync(ct));
    }
  }

  /// <summary>
  /// Builds the <c>_search</c> body, or <c>null</c> when <paramref name="tokens"/> has no usable token
  /// (the search must then return nothing).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  public static JsonObject? BuildSearchBody(SheetSearchRequest request, IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);

    JsonObject? accessFilter = BuildTermsFilter(SolrQuery.SheetAccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    JsonArray filters = new(Term(SolrQuery.DocTypeField, SolrSheetDocument.SheetDocType), accessFilter);
    foreach (JsonObject filter in BuildFilters(request.Filters))
    {
      filters.Add(filter);
    }

    JsonObject body = new()
    {
      ["from"] = request.Offset,
      ["size"] = request.Limit,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject
        {
          ["must"] = OpenSearchMainQuery.Build(request.Query),
          ["filter"] = filters,
        },
      },
      ["collapse"] = new JsonObject { ["field"] = SolrQuery.BundleIdField },
      ["sort"] = new JsonArray(
        Sort("_score", "desc"),
        Sort(SolrQuery.BundleIdField, "asc"),
        Sort(SolrQuery.PositionField, "asc")),
      ["_source"] = ToArray(SourceFields),
      // The sheet count isn't used; the bundle count comes from the aggregation.
      ["track_total_hits"] = false,
      ["aggs"] = new JsonObject
      {
        [TotalAggregation] = new JsonObject
        {
          ["cardinality"] = new JsonObject
          {
            ["field"] = SolrQuery.BundleIdField,
            ["precision_threshold"] = CardinalityPrecisionThreshold,
          },
        },
      },
    };

    if (!string.IsNullOrWhiteSpace(request.Query))
    {
      body["highlight"] = new JsonObject
      {
        ["pre_tags"] = new JsonArray(SearchSnippet.MatchStart.ToString()),
        ["post_tags"] = new JsonArray(SearchSnippet.MatchEnd.ToString()),
        ["fields"] = new JsonObject
        {
          [SolrQuery.PageTextField] = new JsonObject
          {
            ["type"] = "unified",
            ["number_of_fragments"] = 1,
            ["fragment_size"] = SolrSearchService.SnippetSize,
          },
        },
      };
    }

    return body;
  }

  /// <summary>
  /// Builds one filter per given API filter, in <see cref="SolrSearchService.BuildFilterQueries"/>'s
  /// order: <c>terms</c> for value lists, <c>match</c> with every word required for file name and author,
  /// and day <c>range</c>s from the start of the first day to the end of the last (UTC).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public static IReadOnlyList<JsonObject> BuildFilters(SheetSearchFilters filters)
  {
    ArgumentNullException.ThrowIfNull(filters);

    JsonObject?[] candidates =
    [
      filters.DocumentNumbers.Count == 0 ? null : Terms(SolrQuery.DocNumberField, filters.DocumentNumbers.Distinct().Select(n => JsonValue.Create(n))),
      BuildTermsFilter(SolrQuery.ContentTypeField, filters.ContentTypes),
      AllWords(SolrQuery.FileNameField, filters.FileName),
      AllWords(SolrQuery.FileAuthorField, filters.Author),
      DayRange(SolrQuery.FileCreatedField, filters.CreatedFrom, filters.CreatedTo),
      DayRange(SolrQuery.UploadedAtField, filters.UploadedFrom, filters.UploadedTo),
      BuildTermsFilter(SolrQuery.UploadedByField, filters.UploadedBy),
      BuildTermsFilter(SolrQuery.FileMetaField, filters.FileMeta.Select(p => Core.Ingestion.MetadataPairs.Encode(p.Key, p.Value))),
    ];

    return candidates.OfType<JsonObject>().ToList();
  }

  /// <summary>
  /// Builds <c>{"terms":{"field":[...]}}</c> with blank values dropped and duplicates removed, or
  /// <c>null</c> when no value is left.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
  public static JsonObject? BuildTermsFilter(string field, IEnumerable<string> values)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);
    ArgumentNullException.ThrowIfNull(values);

    List<string> distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).ToList();
    return distinct.Count == 0 ? null : Terms(field, distinct.Select(v => JsonValue.Create(v)));
  }

  public async Task UpdateAsync(SearchIndexBatch batch, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(batch);

    string? body = OpenSearchBulk.BuildBody(batch);
    if (body is null)
    {
      return;
    }

    using (StringContent content = new(body, Encoding.UTF8, "application/x-ndjson"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + "_bulk", content, ct))
    {
      response.EnsureSuccessStatusCode();
      OpenSearchBulk.ThrowIfAnyItemFailed(await response.Content.ReadAsStringAsync(ct));
    }
  }

  private static SheetSearchResult ParseSearchResponse(string json)
  {
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      JsonElement root = doc.RootElement;
      long total = root.TryGetProperty("aggregations", out JsonElement aggregations)
        && aggregations.TryGetProperty(TotalAggregation, out JsonElement bundles)
        && bundles.TryGetProperty("value", out JsonElement value)
        && value.ValueKind == JsonValueKind.Number
          ? value.GetInt64()
          : 0;

      List<SheetSearchHit> hits = root.TryGetProperty("hits", out JsonElement hitsElement)
        && hitsElement.TryGetProperty("hits", out JsonElement hitArray)
        && hitArray.ValueKind == JsonValueKind.Array
          ? hitArray.EnumerateArray().Select(ParseHit).ToList()
          : [];
      return new SheetSearchResult(total, hits);
    }
  }

  private static SheetSearchHit ParseHit(JsonElement hit)
  {
    JsonElement source = hit.GetProperty("_source");
    string? uploadedAtText = ReadString(source, SolrQuery.UploadedAtField);
    DateTimeOffset? uploadedAt = DateTimeOffset.TryParse(uploadedAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
      ? parsed
      : null;

    return new SheetSearchHit(
      new Identity(Guid.Parse(ReadString(source, SolrQuery.SheetIdField) ?? string.Empty)),
      new Identity(Guid.Parse(ReadString(source, SolrQuery.BundleIdField) ?? string.Empty)),
      ReadInt64(source, SolrQuery.PositionField) ?? 0,
      ReadInt64(source, SolrQuery.DocNumberField),
      ReadString(source, SolrQuery.FileNameField),
      ReadString(source, SolrQuery.ContentTypeField),
      uploadedAt,
      ReadSnippet(hit));
  }

  // "highlight": { "page_text": ["…"] }; missing when the page text didn't match.
  private static IReadOnlyList<SearchSnippetPart>? ReadSnippet(JsonElement hit)
  {
    if (!hit.TryGetProperty("highlight", out JsonElement highlight)
      || !highlight.TryGetProperty(SolrQuery.PageTextField, out JsonElement fragments)
      || fragments.ValueKind != JsonValueKind.Array
      || fragments.GetArrayLength() == 0)
    {
      return null;
    }

    string? snippet = fragments[0].GetString();
    if (string.IsNullOrEmpty(snippet))
    {
      return null;
    }

    IReadOnlyList<SearchSnippetPart> parts = SearchSnippet.Parse(snippet);
    return parts.Count == 0 ? null : parts;
  }

  private static string? ReadString(JsonElement element, string property) =>
    element.TryGetProperty(property, out JsonElement value) && value.ValueKind != JsonValueKind.Null
      ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString()
      : null;

  private static long? ReadInt64(JsonElement element, string property) =>
    element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;

  private static JsonObject Term(string field, string value) =>
    new() { ["term"] = new JsonObject { [field] = value } };

  private static JsonObject Terms(string field, IEnumerable<JsonNode?> values)
  {
    JsonArray array = new();
    foreach (JsonNode? value in values)
    {
      array.Add(value);
    }

    return new JsonObject { ["terms"] = new JsonObject { [field] = array } };
  }

  // Every word must match; a blank value means no filter.
  private static JsonObject? AllWords(string field, string? words) =>
    string.IsNullOrWhiteSpace(words)
      ? null
      : new JsonObject { ["match"] = new JsonObject { [field] = new JsonObject { ["query"] = words, ["operator"] = "and" } } };

  // From the start of the first day to the end of the last, both whole UTC days; a missing side is open.
  private static JsonObject? DayRange(string field, DateOnly? from, DateOnly? to)
  {
    if (from is null && to is null)
    {
      return null;
    }

    JsonObject range = new() { ["format"] = "strict_date" };
    if (from is DateOnly fromDay)
    {
      range["gte"] = fromDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    if (to is DateOnly toDay)
    {
      // Date math: "lte" with "||/d" rounds up to the last millisecond of that day.
      range["lte"] = toDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "||/d";
    }

    return new JsonObject { ["range"] = new JsonObject { [field] = range } };
  }

  private static JsonObject Sort(string field, string order) =>
    new() { [field] = new JsonObject { ["order"] = order } };

  private static JsonArray ToArray(IEnumerable<string> values)
  {
    JsonArray array = new();
    foreach (string value in values)
    {
      array.Add(value);
    }

    return array;
  }
}