using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// OpenSearch implementation of <see cref="ISearchService"/>. The <see cref="HttpClient.BaseAddress"/>
/// must point at the node and end with <c>/</c>, e.g. <c>http://localhost:9200/</c> (use
/// <see cref="Http.BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// <para>
/// The index holds only sheet documents (<see cref="OpenSearchSheetDocument"/>), written with
/// <c>routing=bundleId</c> so a bundle's sheets share a shard. Access is a <c>terms</c> filter on each
/// sheet's own <c>access_tokens</c> (D8): a sheet keeps the tokens it was indexed with until it is
/// indexed again, so an ACL change must re-index the bundle's sheets (a <c>BundleIndexed</c> message).
/// </para>
/// <para>
/// One hit per bundle comes from <c>collapse</c> on <c>bundle_id</c>, which keeps each bundle's first
/// sheet in the sort (<see cref="BuildSort"/>). For relevance that is <c>_score desc, bundle_id asc,
/// position asc</c>: its best match, the lowest position on a tie. Collapse doesn't change the hit count, so <see cref="SheetSearchResult.Total"/> is a
/// <c>cardinality</c> aggregation on <c>bundle_id</c>: exact up to about
/// <see cref="CardinalityPrecisionThreshold"/> bundles, approximate above (decided acceptable).
/// </para>
/// </remarks>
public sealed class OpenSearchSearchService : ISearchService
{
  /// <summary>The <c>precision_threshold</c> of the bundle count, OpenSearch's maximum.</summary>
  public const int CardinalityPrecisionThreshold = 40_000;

  /// <summary>How many characters a snippet holds, roughly (the highlight's <c>fragment_size</c>).</summary>
  public const int SnippetSize = 160;

  private const string TotalAggregation = "bundles";

  private static readonly string[] SourceFields =
  [
    OpenSearchFields.SheetIdField,
    OpenSearchFields.BundleIdField,
    OpenSearchFields.PositionField,
    OpenSearchFields.DocNumberField,
    OpenSearchFields.FileNameField,
    OpenSearchFields.ContentTypeField,
    OpenSearchFields.UploadedAtField,
    OpenSearchFields.FileTitleField,
    OpenSearchFields.FileAuthorField,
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

    JsonObject? accessFilter = BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    JsonArray filters = new(accessFilter);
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
      ["collapse"] = new JsonObject { ["field"] = OpenSearchFields.BundleIdField },
      ["sort"] = BuildSort(request.Sort, !string.IsNullOrWhiteSpace(request.Query)),
      ["_source"] = ToArray(SourceFields),
      // The sheet count isn't used; the bundle count comes from the aggregation.
      ["track_total_hits"] = false,
      ["aggs"] = new JsonObject
      {
        [TotalAggregation] = new JsonObject
        {
          ["cardinality"] = new JsonObject
          {
            ["field"] = OpenSearchFields.BundleIdField,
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
          [OpenSearchFields.PageTextField] = new JsonObject
          {
            ["type"] = "unified",
            ["number_of_fragments"] = 1,
            ["fragment_size"] = SnippetSize,
          },
        },
      };
    }

    return body;
  }

  /// <summary>
  /// Builds the sort: the order's own field first, then <c>bundle_id asc, position asc</c>, so the order
  /// is stable across pages and each bundle is shown by its lowest-position sheet among equals.
  /// Relevance is <c>_score desc</c>; without a query every score is equal, so it sorts newest uploaded
  /// first instead. Sheets without the field (no upload time or document number) come last.
  /// </summary>
  /// <param name="sort">The order asked for.</param>
  /// <param name="hasQuery"><c>true</c> when the search box text isn't blank.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sort"/> isn't a known order.</exception>
  public static JsonArray BuildSort(SearchSort sort, bool hasQuery)
  {
    JsonObject first = sort switch
    {
      SearchSort.Relevance when hasQuery => Sort("_score", "desc"),
      SearchSort.Relevance or SearchSort.UploadedNewest => Sort(OpenSearchFields.UploadedAtField, "desc", "_last"),
      SearchSort.UploadedOldest => Sort(OpenSearchFields.UploadedAtField, "asc", "_last"),
      SearchSort.DocumentNumber => Sort(OpenSearchFields.DocNumberField, "asc", "_last"),
      _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown search order."),
    };

    return new JsonArray(
      first,
      Sort(OpenSearchFields.BundleIdField, "asc"),
      Sort(OpenSearchFields.PositionField, "asc"));
  }

  /// <summary>
  /// Builds one filter per given API filter, in the order of <see cref="SheetSearchFilters"/>'s
  /// properties: <c>terms</c> for value lists, <c>match</c> with every word required for file name and author,
  /// and day <c>range</c>s from the start of the first day to the end of the last (UTC).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public static IReadOnlyList<JsonObject> BuildFilters(SheetSearchFilters filters)
  {
    ArgumentNullException.ThrowIfNull(filters);

    JsonObject?[] candidates =
    [
      filters.DocumentNumbers.Count == 0 ? null : Terms(OpenSearchFields.DocNumberField, filters.DocumentNumbers.Distinct().Select(n => JsonValue.Create(n))),
      BuildTermsFilter(OpenSearchFields.ContentTypeField, filters.ContentTypes),
      AllWords(OpenSearchFields.FileNameField, filters.FileName),
      AllWords(OpenSearchFields.FileAuthorField, filters.Author),
      DayRange(OpenSearchFields.FileCreatedField, filters.CreatedFrom, filters.CreatedTo),
      DayRange(OpenSearchFields.UploadedAtField, filters.UploadedFrom, filters.UploadedTo),
      BuildTermsFilter(OpenSearchFields.UploadedByField, filters.UploadedBy),
      BuildTermsFilter(OpenSearchFields.FileMetaField, filters.FileMeta.Select(p => Core.Ingestion.MetadataPairs.Encode(p.Key, p.Value))),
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

  /// <summary>
  /// Writes the batch: one <c>_bulk</c> for the sheet documents to index and delete, then, when bundles
  /// were deleted, a <c>_refresh</c> (so the query sees every sheet written so far) and one
  /// <c>_delete_by_query</c> per bundle on <c>bundle_id</c>, routed to the bundle's shard. Any failure throws.
  /// </summary>
  public async Task UpdateAsync(SearchIndexBatch batch, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(batch);

    string? body = OpenSearchBulk.BuildBody(batch);
    if (body is not null)
    {
      using (StringContent content = new(body, Encoding.UTF8, "application/x-ndjson"))
      using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + "_bulk", content, ct))
      {
        response.EnsureSuccessStatusCode();
        OpenSearchBulk.ThrowIfAnyItemFailed(await response.Content.ReadAsStringAsync(ct));
      }
    }

    List<Identity> bundleDeletes = batch.BundleDeletes.Distinct().ToList();
    if (bundleDeletes.Count == 0)
    {
      return;
    }

    using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + "_refresh", null, ct))
    {
      response.EnsureSuccessStatusCode();
    }

    foreach (Identity bundleId in bundleDeletes)
    {
      await DeleteBundleSheetsAsync(bundleId, ct);
    }
  }

  /// <summary>The <c>_delete_by_query</c> URL (relative to the index) that deletes a bundle's sheets.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  public static string BuildDeleteByQueryUrl(Identity bundleId)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return "_delete_by_query?routing=" + Uri.EscapeDataString(bundleId.Value.ToString("D")) + "&conflicts=proceed&refresh=true";
  }

  /// <summary>The <c>_delete_by_query</c> body: every document whose <c>bundle_id</c> is the bundle's.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  public static JsonObject BuildDeleteByQueryBody(Identity bundleId)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    return new JsonObject { ["query"] = Term(OpenSearchFields.BundleIdField, bundleId.Value.ToString("D")) };
  }

  // A version conflict means another write got there first (conflicts=proceed counts it and goes on);
  // any entry in "failures" means a sheet may still be in the index, so the message is retried.
  private async Task DeleteBundleSheetsAsync(Identity bundleId, CancellationToken ct)
  {
    using (StringContent content = new(BuildDeleteByQueryBody(bundleId).ToJsonString(), Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + BuildDeleteByQueryUrl(bundleId), content, ct))
    {
      response.EnsureSuccessStatusCode();
      using (JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)))
      {
        if (doc.RootElement.TryGetProperty("failures", out JsonElement failures)
          && failures.ValueKind == JsonValueKind.Array
          && failures.GetArrayLength() > 0)
        {
          throw new HttpRequestException("Deleting the sheets of bundle " + bundleId.Value + " failed: " + failures[0].ToString());
        }
      }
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
    string? uploadedAtText = ReadString(source, OpenSearchFields.UploadedAtField);
    DateTimeOffset? uploadedAt = DateTimeOffset.TryParse(uploadedAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
      ? parsed
      : null;

    return new SheetSearchHit(
      new Identity(Guid.Parse(ReadString(source, OpenSearchFields.SheetIdField) ?? string.Empty)),
      new Identity(Guid.Parse(ReadString(source, OpenSearchFields.BundleIdField) ?? string.Empty)),
      ReadInt64(source, OpenSearchFields.PositionField) ?? 0,
      ReadInt64(source, OpenSearchFields.DocNumberField),
      ReadString(source, OpenSearchFields.FileNameField),
      ReadString(source, OpenSearchFields.ContentTypeField),
      uploadedAt,
      ReadSnippet(hit),
      ReadString(source, OpenSearchFields.FileTitleField),
      ReadString(source, OpenSearchFields.FileAuthorField));
  }

  // "highlight": { "page_text": ["…"] }; missing when the page text didn't match.
  private static IReadOnlyList<SearchSnippetPart>? ReadSnippet(JsonElement hit)
  {
    if (!hit.TryGetProperty("highlight", out JsonElement highlight)
      || !highlight.TryGetProperty(OpenSearchFields.PageTextField, out JsonElement fragments)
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

  private static JsonObject Sort(string field, string order, string missing) =>
    new() { [field] = new JsonObject { ["order"] = order, ["missing"] = missing } };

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