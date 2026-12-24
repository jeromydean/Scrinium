using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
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
/// <para>
/// Each bundle's matching sheets (SEARCH-17) come from the collapse's <c>inner_hits</c>
/// (<see cref="MatchingPagesInnerHits"/>), lowest position first; their <c>hits.total</c> is the bundle's
/// number of matching sheets. The number of matching sheets across bundles (SEARCH-22) is
/// <c>track_total_hits</c>, which counts sheets, not bundles. It counts exactly: at 1M sheets that cost
/// nothing measurable, because the collapse already visits every matching sheet
/// (<c>docs/benchmarks/search-benchmark.md</c>).
/// </para>
/// </remarks>
public sealed class OpenSearchSearchService : ISearchService
{
  /// <summary>The <c>precision_threshold</c> of the bundle count, OpenSearch's maximum.</summary>
  public const int CardinalityPrecisionThreshold = 40_000;

  /// <summary>How many characters a snippet holds, roughly (the highlight's <c>fragment_size</c>).</summary>
  public const int SnippetSize = 160;

  /// <summary>The name of the collapse's inner hits that list a bundle's matching sheets.</summary>
  public const string MatchingPagesInnerHits = "pages";

  /// <summary>How many of the compared pages' most telling words a "similar" query uses (<c>max_query_terms</c>).</summary>
  public const int SimilarMaxQueryTerms = 50;

  private const string TotalAggregation = "bundles";

  private static readonly string[] MatchingSheetSourceFields =
  [
    OpenSearchFields.SheetIdField,
    OpenSearchFields.PositionField,
  ];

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
    OpenSearchFields.TitleField,
    OpenSearchFields.DocumentTypeField,
    OpenSearchFields.TagsField,
    OpenSearchFields.PageCountField,
  ];

  private readonly HttpClient _httpClient;
  private readonly string _indexName;
  private readonly string _indexPath;
  private readonly SearchActivity _activity;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the service for one index.</summary>
  /// <param name="httpClient">A client whose base address is the node.</param>
  /// <param name="indexName">The index name.</param>
  /// <param name="activity">Where each search's round trip and <c>took</c> are recorded (ADMIN-4); index writes aren't.</param>
  /// <param name="timeProvider">The clock the round trips are timed with.</param>
  /// <exception cref="ArgumentNullException"><paramref name="httpClient"/>, <paramref name="activity"/> or <paramref name="timeProvider"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="indexName"/> is blank.</exception>
  public OpenSearchSearchService(HttpClient httpClient, string indexName, SearchActivity activity, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
    ArgumentNullException.ThrowIfNull(activity);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _httpClient = httpClient;
    _indexName = indexName;
    _indexPath = Uri.EscapeDataString(indexName) + "/";
    _activity = activity;
    _timeProvider = timeProvider;
  }

  public async Task<SheetSearchResult> SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(request.Filters);
    ArgumentOutOfRangeException.ThrowIfNegative(request.Offset);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.Limit, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(request.MatchingPages);

    JsonObject? body = BuildSearchBody(request, tokens);
    if (body is null)
    {
      // Fail closed: a caller without tokens can see nothing.
      return SheetSearchResult.Empty;
    }

    return await MeasureAsync(SearchCallKind.Search, body, ParseSearchResponse, r => r.TookMs, ct);
  }

  /// <summary>Counts the facets with <see cref="OpenSearchFacetsQuery"/>; no usable token returns no counts without asking the index.</summary>
  public async Task<SheetFacetResult> GetFacetsAsync(SheetFacetRequest request, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);

    JsonObject? body = OpenSearchFacetsQuery.Build(request, tokens);
    if (body is null)
    {
      return SheetFacetResult.Empty(request.Histogram.Interval);
    }

    return await MeasureAsync(SearchCallKind.Facets, body, json => OpenSearchFacetsQuery.Parse(json, request.Histogram.Interval), r => r.TookMs, ct);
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
    foreach (JsonObject filter in BuildFilters(request.Filters, request.TimeZoneId))
    {
      filters.Add(filter);
    }

    bool hasQuery = !string.IsNullOrWhiteSpace(request.Query);
    JsonObject collapse = new() { ["field"] = OpenSearchFields.BundleIdField };
    if (BuildMatchingPagesInnerHits(request.MatchingPages, hasQuery) is JsonObject innerHits)
    {
      collapse["inner_hits"] = innerHits;
    }

    JsonObject main = new()
    {
      ["must"] = OpenSearchMainQuery.Build(request.Query),
      ["filter"] = filters,
    };
    if (OpenSearchMainQuery.BuildTitleBonus(request.Query) is JsonObject titleBonus)
    {
      main["should"] = new JsonArray(titleBonus);
    }

    JsonObject body = new()
    {
      ["from"] = request.Offset,
      ["size"] = request.Limit,
      ["query"] = new JsonObject { ["bool"] = main },
      ["collapse"] = collapse,
      ["sort"] = BuildSort(request.Sort, hasQuery),
      ["_source"] = ToArray(SourceFields),
      // Counts matching sheets (SEARCH-22); the bundle count comes from the aggregation.
      ["track_total_hits"] = true,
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

    if (hasQuery)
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

  public async Task<SheetSearchResult> FindSimilarAsync(SimilarSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);

    JsonObject? body = BuildSimilarBody(request, tokens, _indexName);
    if (body is null)
    {
      return SheetSearchResult.Empty;
    }

    SheetSearchResult result = await MeasureAsync(SearchCallKind.Similar, body, ParseSearchResponse, r => r.TookMs, ct);
    return result with { Total = result.Hits.Count };
  }

  // Sends a _search, parses the answer and records the call (ADMIN-4). Every failure but the caller's own cancellation
  // is recorded and rethrown.
  private async Task<T> MeasureAsync<T>(SearchCallKind kind, JsonObject body, Func<string, T> parse, Func<T, long> tookMs, CancellationToken ct)
  {
    long started = _timeProvider.GetTimestamp();
    try
    {
      (string json, TimeSpan elapsed) = await SendSearchAsync(body, ct);
      T result = parse(json);
      _activity.RecordOpenSearch(kind, SearchOutcome.Succeeded, elapsed, tookMs(result));
      return result;
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
      _activity.RecordOpenSearch(kind, SearchOutcome.Failed, _timeProvider.GetElapsedTime(started), null);
      throw;
    }
  }

  // The answer's text and the round trip: sending (with the resilience pipeline's retries) and reading, no JSON work.
  private async Task<(string Json, TimeSpan Elapsed)> SendSearchAsync(JsonObject body, CancellationToken ct)
  {
    using (StringContent content = new(body.ToJsonString(), Encoding.UTF8, "application/json"))
    {
      long started = _timeProvider.GetTimestamp();
      using (HttpResponseMessage response = await _httpClient.PostAsync(_indexPath + "_search", content, ct))
      {
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(ct);
        return (json, _timeProvider.GetElapsedTime(started));
      }
    }
  }

  /// <summary>
  /// Builds the <c>_search</c> body of "documents like this one" (SEARCH-19), or <c>null</c> when
  /// <paramref name="tokens"/> has no usable token. A <c>more_like_this</c> query on the page text whose <c>like</c>
  /// items are the bundle's sheet documents, each with the bundle as its routing, so OpenSearch reads their text
  /// itself. The caller's access filter applies, the bundle itself is left out, and <c>collapse</c> keeps one hit
  /// per bundle, its most similar sheet, best first.
  /// </summary>
  /// <remarks>
  /// Every term counts from its first use on a page and its first page in the index (<c>min_term_freq</c> and
  /// <c>min_doc_freq</c> 1), so short documents and a small index still find something; common words are already
  /// gone (the page text analyzer drops English stop words). <c>minimum_should_match</c> stays at 30% of the chosen
  /// terms, which keeps unrelated documents out.
  /// </remarks>
  /// <param name="request">The bundle, its sheets and the limit.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="indexName">The index (or alias) the sheet documents are read from.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The request names no sheet, or <paramref name="indexName"/> is blank.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The request's limit is below 1.</exception>
  public static JsonObject? BuildSimilarBody(SimilarSearchRequest request, IEnumerable<string> tokens, string indexName)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(request.SheetIds);
    ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.Limit, 1);
    if (request.SheetIds.Count == 0)
    {
      throw new ArgumentException("At least one sheet is needed to compare with.", nameof(request));
    }

    JsonObject? accessFilter = BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    string bundleId = request.BundleId.Value.ToString("D");
    JsonArray like = new();
    foreach (Identity sheetId in request.SheetIds.Distinct())
    {
      like.Add(new JsonObject
      {
        ["_index"] = indexName,
        ["_id"] = OpenSearchDocumentIds.ForSheet(request.BundleId, sheetId),
        ["routing"] = bundleId,
      });
    }

    return new JsonObject
    {
      ["size"] = request.Limit,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject
        {
          ["must"] = new JsonObject
          {
            ["more_like_this"] = new JsonObject
            {
              ["fields"] = new JsonArray(OpenSearchFields.PageTextField),
              ["like"] = like,
              ["min_term_freq"] = 1,
              ["min_doc_freq"] = 1,
              ["max_query_terms"] = SimilarMaxQueryTerms,
            },
          },
          ["filter"] = new JsonArray(accessFilter),
          ["must_not"] = new JsonArray(Term(OpenSearchFields.BundleIdField, bundleId)),
        },
      },
      ["collapse"] = new JsonObject { ["field"] = OpenSearchFields.BundleIdField },
      ["sort"] = new JsonArray(Sort("_score", "desc"), Sort(OpenSearchFields.BundleIdField, "asc"), Sort(OpenSearchFields.PositionField, "asc")),
      ["_source"] = ToArray(SourceFields),
      ["track_total_hits"] = false,
    };
  }

  /// <summary>
  /// Builds the collapse's <c>inner_hits</c> that list each bundle's matching sheets, lowest position first,
  /// or <c>null</c> when <paramref name="matchingPages"/> is 0. A blank query matches every sheet, so it
  /// asks for no sheets (<c>size</c> 0), only their count.
  /// </summary>
  /// <param name="matchingPages">How many sheets to list per bundle.</param>
  /// <param name="hasQuery"><c>true</c> when the search box text isn't blank.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="matchingPages"/> is negative.</exception>
  public static JsonObject? BuildMatchingPagesInnerHits(int matchingPages, bool hasQuery)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(matchingPages);
    if (matchingPages == 0)
    {
      return null;
    }

    if (!hasQuery)
    {
      return new JsonObject { ["name"] = MatchingPagesInnerHits, ["size"] = 0, ["_source"] = false };
    }

    return new JsonObject
    {
      ["name"] = MatchingPagesInnerHits,
      ["size"] = matchingPages,
      ["_source"] = ToArray(MatchingSheetSourceFields),
      ["sort"] = new JsonArray(Sort(OpenSearchFields.PositionField, "asc")),
    };
  }

  /// <summary>
  /// Builds the sort: the order's own field first, then <c>bundle_id asc, position asc</c>, so the order
  /// is stable across pages and each bundle is shown by its lowest-position sheet among equals.
  /// Relevance is <c>_score desc</c>; without a query every score is equal, so it sorts newest uploaded
  /// first instead. Sheets without the field (no author, an unknown file type) come last in both
  /// directions. The collapse keeps each bundle's first sheet in this order, so the row shows the value
  /// it was sorted by (UI-30).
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
      SearchSort.DocumentNumberAscending => Sort(OpenSearchFields.DocNumberField, "asc", "_last"),
      SearchSort.DocumentNumberDescending => Sort(OpenSearchFields.DocNumberField, "desc", "_last"),
      SearchSort.TitleAscending => Sort(OpenSearchFields.SortTitleField, "asc", "_last"),
      SearchSort.TitleDescending => Sort(OpenSearchFields.SortTitleField, "desc", "_last"),
      SearchSort.AuthorAscending => Sort(OpenSearchFields.SortAuthorField, "asc", "_last"),
      SearchSort.AuthorDescending => Sort(OpenSearchFields.SortAuthorField, "desc", "_last"),
      SearchSort.PagesAscending => Sort(OpenSearchFields.PageCountField, "asc", "_last"),
      SearchSort.PagesDescending => Sort(OpenSearchFields.PageCountField, "desc", "_last"),
      SearchSort.FileTypeAscending => Sort(OpenSearchFields.FileTypeField, "asc", "_last"),
      SearchSort.FileTypeDescending => Sort(OpenSearchFields.FileTypeField, "desc", "_last"),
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
  /// and day <c>range</c>s from the start of the first day to the end of the last, in <paramref name="timeZoneId"/>.
  /// </summary>
  /// <param name="filters">The filters.</param>
  /// <param name="timeZoneId">The IANA time zone of the day filters; UTC when blank.</param>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public static IReadOnlyList<JsonObject> BuildFilters(SheetSearchFilters filters, string? timeZoneId = null) =>
    BuildKeyedFilters(filters, timeZoneId).Select(f => f.Clause).ToList();

  /// <summary>
  /// The clauses of <see cref="BuildFilters"/>, in the same order, each with the facet whose own filter it is
  /// (<see cref="SearchFilterKey"/>), so the facets request can leave one out (POC-6).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  internal static IReadOnlyList<(SearchFilterKey Key, JsonObject Clause)> BuildKeyedFilters(SheetSearchFilters filters, string? timeZoneId)
  {
    ArgumentNullException.ThrowIfNull(filters);

    (SearchFilterKey Key, JsonObject? Clause)[] candidates =
    [
      (SearchFilterKey.DocumentNumber, filters.DocumentNumbers.Count == 0 ? null : Terms(OpenSearchFields.DocNumberField, filters.DocumentNumbers.Distinct().Select(n => JsonValue.Create(n)))),
      (SearchFilterKey.FileType, BuildTermsFilter(OpenSearchFields.ContentTypeField, filters.ContentTypes)),
      (SearchFilterKey.Other, AllWords(OpenSearchFields.FileNameField, filters.FileName)),
      (SearchFilterKey.Other, AllWords(OpenSearchFields.FileAuthorField, filters.Author)),
      (SearchFilterKey.Other, DayRange(OpenSearchFields.FileCreatedField, filters.CreatedFrom, filters.CreatedTo, timeZoneId)),
      (SearchFilterKey.Uploaded, DayRange(OpenSearchFields.UploadedAtField, filters.UploadedFrom, filters.UploadedTo, timeZoneId)),
      (SearchFilterKey.UploadedBy, BuildTermsFilter(OpenSearchFields.UploadedByField, filters.UploadedBy)),
      (SearchFilterKey.Other, BuildTermsFilter(OpenSearchFields.FileMetaField, filters.FileMeta.Select(p => Core.Ingestion.MetadataPairs.Encode(p.Key, p.Value)))),
      (SearchFilterKey.DocumentType, DocumentTypeFilter(filters.DocumentTypeIds, filters.IncludeUntyped)),
      (SearchFilterKey.Tags, BuildTermsFilter(OpenSearchFields.TagsField, filters.TagIds.Select(t => t.ToString()))),
      (SearchFilterKey.RoutedToMe, BuildTermsFilter(OpenSearchFields.TagsField, filters.RoutedTagIds.Select(t => t.ToString()))),
    ];

    List<(SearchFilterKey Key, JsonObject Clause)> clauses = [];
    foreach ((SearchFilterKey key, JsonObject? clause) in candidates)
    {
      if (clause is not null)
      {
        clauses.Add((key, clause));
      }
    }

    return clauses;
  }

  /// <summary>Whether <paramref name="timeZoneId"/> means UTC: blank, <c>UTC</c> or <c>Etc/UTC</c>.</summary>
  internal static bool IsUtc(string? timeZoneId) =>
    string.IsNullOrWhiteSpace(timeZoneId)
    || string.Equals(timeZoneId, "UTC", StringComparison.OrdinalIgnoreCase)
    || string.Equals(timeZoneId, "Etc/UTC", StringComparison.OrdinalIgnoreCase);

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

  /// <summary>Writes the batch to the live index through the alias; see <see cref="UpdateAsync(SearchIndexBatch, IndexTargets, CancellationToken)"/>.</summary>
  public Task UpdateAsync(SearchIndexBatch batch, CancellationToken ct = default) => UpdateAsync(batch, IndexTargets.LiveOnly, ct);

  /// <summary>
  /// Writes the batch: one <c>_bulk</c> for the sheet documents to index and delete (on the one index's path, or
  /// on the node's <c>_bulk</c> with <c>_index</c> on every action when there are two), then, when bundles were
  /// deleted, per index a <c>_refresh</c> (so the query sees every sheet written so far) and one
  /// <c>_delete_by_query</c> per bundle on <c>bundle_id</c>, routed to the bundle's shard. Any failure throws.
  /// </summary>
  public async Task UpdateAsync(SearchIndexBatch batch, IndexTargets targets, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(batch);
    ArgumentNullException.ThrowIfNull(targets);

    List<string> indexes = [];
    if (targets.Live)
    {
      indexes.Add(_indexName);
    }

    if (targets.RebuildIndex is { } rebuildIndex && !string.Equals(rebuildIndex, _indexName, StringComparison.Ordinal))
    {
      indexes.Add(rebuildIndex);
    }

    if (indexes.Count == 0)
    {
      return;
    }

    string? body = indexes.Count == 1 ? OpenSearchBulk.BuildBody(batch) : OpenSearchBulk.BuildBody(batch, indexes);
    if (body is not null)
    {
      string url = indexes.Count == 1 ? IndexPath(indexes[0]) + "_bulk" : "_bulk";
      using (StringContent content = new(body, Encoding.UTF8, "application/x-ndjson"))
      using (HttpResponseMessage response = await _httpClient.PostAsync(url, content, ct))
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

    foreach (string index in indexes)
    {
      string indexPath = IndexPath(index);
      using (HttpResponseMessage response = await _httpClient.PostAsync(indexPath + "_refresh", null, ct))
      {
        response.EnsureSuccessStatusCode();
      }

      foreach (Identity bundleId in bundleDeletes)
      {
        await DeleteBundleSheetsAsync(indexPath, bundleId, ct);
      }
    }
  }

  private string IndexPath(string index) =>
    string.Equals(index, _indexName, StringComparison.Ordinal) ? _indexPath : Uri.EscapeDataString(index) + "/";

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
  private async Task DeleteBundleSheetsAsync(string indexPath, Identity bundleId, CancellationToken ct)
  {
    using (StringContent content = new(BuildDeleteByQueryBody(bundleId).ToJsonString(), Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(indexPath + BuildDeleteByQueryUrl(bundleId), content, ct))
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

  /// <summary>
  /// Reads a <c>_search</c> response: the bundle count, the hits with their matching sheets, the number of
  /// matching sheets (when counted) and <c>took</c>.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  /// <exception cref="JsonException"><paramref name="json"/> isn't JSON.</exception>
  public static SheetSearchResult ParseSearchResponse(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      JsonElement root = doc.RootElement;
      long total = root.TryGetProperty("aggregations", out JsonElement aggregations)
        && aggregations.TryGetProperty(TotalAggregation, out JsonElement bundles)
        && bundles.TryGetProperty("value", out JsonElement value)
        && value.ValueKind == JsonValueKind.Number
          ? value.GetInt64()
          : 0;

      bool hasHits = root.TryGetProperty("hits", out JsonElement hitsElement);
      List<SheetSearchHit> hits = hasHits
        && hitsElement.TryGetProperty("hits", out JsonElement hitArray)
        && hitArray.ValueKind == JsonValueKind.Array
          ? hitArray.EnumerateArray().Select(ParseHit).ToList()
          : [];
      (long? matchingSheets, bool isLowerBound) = hasHits ? ReadTotal(hitsElement) : (null, false);
      return new SheetSearchResult(total, hits)
      {
        MatchingSheetTotal = matchingSheets,
        MatchingSheetTotalIsLowerBound = isLowerBound,
        TookMs = ReadInt64(root, "took") ?? 0,
      };
    }
  }

  // "total": { "value": 12, "relation": "eq" | "gte" }; missing when track_total_hits is false.
  private static (long? Value, bool IsLowerBound) ReadTotal(JsonElement hits)
  {
    if (!hits.TryGetProperty("total", out JsonElement total) || total.ValueKind != JsonValueKind.Object)
    {
      return (null, false);
    }

    long? value = ReadInt64(total, "value");
    bool isLowerBound = value is not null && ReadString(total, "relation") == "gte";
    return (value, isLowerBound);
  }

  // "inner_hits": { "pages": { "hits": { "total": {...}, "hits": [ { "_source": {...} } ] } } }
  private static (IReadOnlyList<MatchingSheet>? Sheets, long? Count) ReadMatchingSheets(JsonElement hit)
  {
    if (!hit.TryGetProperty("inner_hits", out JsonElement innerHits)
      || !innerHits.TryGetProperty(MatchingPagesInnerHits, out JsonElement pages)
      || !pages.TryGetProperty("hits", out JsonElement pageHits))
    {
      return (null, null);
    }

    (long? count, _) = ReadTotal(pageHits);
    if (!pageHits.TryGetProperty("hits", out JsonElement array) || array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
    {
      return (null, count);
    }

    List<MatchingSheet> sheets = [];
    foreach (JsonElement page in array.EnumerateArray())
    {
      if (page.TryGetProperty("_source", out JsonElement source)
        && Guid.TryParse(ReadString(source, OpenSearchFields.SheetIdField), out Guid sheetId))
      {
        sheets.Add(new MatchingSheet(new Identity(sheetId), ReadInt64(source, OpenSearchFields.PositionField) ?? 0));
      }
    }

    return (sheets, count);
  }

  private static SheetSearchHit ParseHit(JsonElement hit)
  {
    JsonElement source = hit.GetProperty("_source");
    string? uploadedAtText = ReadString(source, OpenSearchFields.UploadedAtField);
    DateTimeOffset? uploadedAt = DateTimeOffset.TryParse(uploadedAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
      ? parsed
      : null;
    (IReadOnlyList<MatchingSheet>? matchingSheets, long? matchingSheetCount) = ReadMatchingSheets(hit);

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
      ReadString(source, OpenSearchFields.FileAuthorField),
      matchingSheets,
      matchingSheetCount,
      ReadString(source, OpenSearchFields.TitleField),
      ReadIds(source, OpenSearchFields.DocumentTypeField).FirstOrDefault(),
      ReadIds(source, OpenSearchFields.TagsField) is { Count: > 0 } tagIds ? tagIds : null,
      ReadInt64(source, OpenSearchFields.PageCountField) is long pageCount and >= 0 and <= int.MaxValue ? (int)pageCount : null);
  }

  // A keyword field of GUIDs, one value or an array; values that aren't GUIDs are skipped.
  private static List<Identity> ReadIds(JsonElement source, string property)
  {
    List<Identity> ids = [];
    if (!source.TryGetProperty(property, out JsonElement value))
    {
      return ids;
    }

    IEnumerable<JsonElement> values = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
    foreach (JsonElement item in values)
    {
      if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out Guid id))
      {
        ids.Add(new Identity(id));
      }
    }

    return ids;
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

  // Any of the types, or (with includeUntyped) no type at all; neither given means no filter.
  private static JsonObject? DocumentTypeFilter(IReadOnlyList<Guid> typeIds, bool includeUntyped)
  {
    JsonObject? terms = BuildTermsFilter(OpenSearchFields.DocumentTypeField, typeIds.Select(t => t.ToString()));
    if (!includeUntyped)
    {
      return terms;
    }

    JsonObject untyped = new()
    {
      ["bool"] = new JsonObject
      {
        ["must_not"] = new JsonArray(new JsonObject { ["exists"] = new JsonObject { ["field"] = OpenSearchFields.DocumentTypeField } }),
      },
    };
    if (terms is null)
    {
      return untyped;
    }

    return new JsonObject
    {
      ["bool"] = new JsonObject
      {
        ["should"] = new JsonArray(terms, untyped),
        ["minimum_should_match"] = 1,
      },
    };
  }

  // Every word must match; a blank value means no filter.
  private static JsonObject? AllWords(string field, string? words) =>
    string.IsNullOrWhiteSpace(words)
      ? null
      : new JsonObject { ["match"] = new JsonObject { [field] = new JsonObject { ["query"] = words, ["operator"] = "and" } } };

  // From the start of the first day to the end of the last, both whole days in the time zone (SEARCH-6); a missing
  // side is open. UTC sends no time_zone, so its body is the same as before SEARCH-6.
  internal static JsonObject? DayRange(string field, DateOnly? from, DateOnly? to, string? timeZoneId)
  {
    if (from is null && to is null)
    {
      return null;
    }

    JsonObject range = new() { ["format"] = "strict_date" };
    if (!IsUtc(timeZoneId))
    {
      range["time_zone"] = timeZoneId;
    }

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