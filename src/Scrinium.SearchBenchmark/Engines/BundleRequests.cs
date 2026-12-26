using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Engines;

/// <summary>
/// SEARCH-24's requests as its benchmark measured them, against an index with bundle entries. Each starts as the request of
/// before (<see cref="PreviousRequests"/>) and is changed where the design differs; <see cref="OpenSearchBundleQuery"/> is what was built from them.
/// </summary>
public static class BundleRequests
{
  /// <summary>
  /// The positions OpenSearch leaves between two pages of the bundle text. Longer than a page has words, so
  /// <see cref="TogetherSlop"/> covers a whole page but never reaches the next.
  /// </summary>
  public const int PageGap = 2000;

  /// <summary>How far apart two words may be and still count as together: one below <see cref="PageGap"/>.</summary>
  public const int TogetherSlop = PageGap - 1;

  /// <summary>
  /// The score added when all words are on one page. A fixed amount above usual text scores (as
  /// <see cref="OpenSearchMainQuery.TitleMatchBonus"/>, but below it): a sloppy phrase's own score fades to almost
  /// nothing over a hundred words.
  /// </summary>
  public const int TogetherBonus = 50;

  /// <summary>The search request production sent before SEARCH-24.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  public static JsonObject BuildToday(BundleQuery query, IReadOnlyList<string> tokens, int rows)
  {
    ArgumentNullException.ThrowIfNull(query);
    return Production(query.Text, tokens, rows, RequestShapes.MatchingPagesPerHit);
  }

  /// <summary>The first request: finds, sorts and counts bundles on their entries.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  public static JsonObject BuildFirst(BundleQuery query, IReadOnlyList<string> tokens, int rows)
  {
    ArgumentNullException.ThrowIfNull(query);
    JsonObject body = Production(query.Text, tokens, rows, 0);
    body.Remove("collapse");
    body.Remove("aggs");
    body.Remove("highlight");

    // One entry per bundle: its position no longer breaks ties.
    JsonArray sort = body["sort"]!.AsArray(); // Always set by the production request.
    sort.RemoveAt(sort.Count - 1);

    JsonObject main = MainQuery(body);
    SearchBundleText(main);
    main["filter"]!.AsArray().Add(DocType(BenchFields.BundleDocType));
    if (query.Required.Count > 1 && !query.IsPhrase)
    {
      JsonObject together = new()
      {
        ["constant_score"] = new JsonObject
        {
          ["filter"] = new JsonObject
          {
            ["match_phrase"] = new JsonObject
            {
              [BenchFields.BundleText] = new JsonObject { ["query"] = string.Join(' ', query.Required), ["slop"] = TogetherSlop },
            },
          },
          ["boost"] = TogetherBonus,
        },
      };
      if (main["should"] is JsonArray should)
      {
        should.Add(together);
      }
      else
      {
        main["should"] = new JsonArray(together);
      }
    }

    return body;
  }

  /// <summary>
  /// The second request: for <paramref name="bundleIds"/> only, each bundle's best page with a snippet, and its matching
  /// pages. Any word is enough, excluded words are left out, and only what is on a page counts (not the title or file name).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The query is blank, there are no bundles, or there are no usable tokens.</exception>
  public static JsonObject BuildSecond(BundleQuery query, IReadOnlyList<string> bundleIds, IReadOnlyList<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(bundleIds);
    if (query.IsBlank || bundleIds.Count == 0)
    {
      throw new ArgumentException("The second request needs words and bundles.", nameof(query));
    }

    JsonObject body = Production(query.PageText, tokens, bundleIds.Count, RequestShapes.MatchingPagesPerHit);
    body.Remove("aggs");
    body["track_total_hits"] = false;
    JsonObject main = MainQuery(body);
    main.Remove("should");
    JsonObject words = main["must"]!["simple_query_string"]!.AsObject(); // The query isn't blank.
    words["default_operator"] = "or";
    words["fields"] = new JsonArray(OpenSearchFields.PageTextField, OpenSearchFields.BarcodesField);
    JsonArray filter = main["filter"]!.AsArray();
    filter.Add(DocType(BenchFields.SheetDocType));
    filter.Add(OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.BundleIdField, bundleIds));
    return body;
  }

  /// <summary>The facets request of <paramref name="kind"/> production sent before SEARCH-24.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The kind has no facets, or there are no usable tokens.</exception>
  public static JsonObject BuildFacetsToday(BundleQueryKind kind, BundleQuery query, IReadOnlyList<string> tokens, BenchProperties properties)
  {
    ArgumentNullException.ThrowIfNull(query);
    if (!kind.IsFacets())
    {
      throw new ArgumentException("Only the facet kinds send a facets request.", nameof(kind));
    }

    QueryKind filters = kind == BundleQueryKind.FacetsFiltered ? QueryKind.FacetFiltered : QueryKind.Facet;
    SheetFacetRequest request = OpenSearchBenchEngine.FacetRequest(filters, properties) with { Query = query.Text };
    return PreviousRequests.BuildFacets(request, tokens);
  }

  /// <summary>The facets on bundle entries: the same facets, each bucket counted by its <c>doc_count</c>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The kind has no facets, or there are no usable tokens.</exception>
  public static JsonObject BuildFacets(BundleQueryKind kind, BundleQuery query, IReadOnlyList<string> tokens, BenchProperties properties)
  {
    JsonObject body = BuildFacetsToday(kind, query, tokens, properties);
    JsonObject main = MainQuery(body);
    SearchBundleText(main);
    main["filter"]!.AsArray().Add(DocType(BenchFields.BundleDocType));
    CountEntries(body["aggs"]!.AsObject()); // Always set by the production request.
    return body;
  }

  /// <summary>Reads the first request's answer: <c>took</c>, the exact total and the bundle ids, in order.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  public static SelectResult ParseFirst(string json, double roundTripMs)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument document = JsonDocument.Parse(json))
    {
      JsonElement hits = document.RootElement.GetProperty("hits");
      return new SelectResult(
        document.RootElement.GetProperty("took").GetInt32(),
        hits.GetProperty("total").GetProperty("value").GetInt64(),
        roundTripMs,
        hits.GetProperty("hits").EnumerateArray().Select(BundleId).ToList());
    }
  }

  /// <summary>Reads the second request's answer: <c>took</c> and one <see cref="PageHit"/> per bundle with a matching page.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  public static (int TookMs, IReadOnlyList<PageHit> Hits) ParseSecond(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument document = JsonDocument.Parse(json))
    {
      List<PageHit> pages = [];
      foreach (JsonElement hit in document.RootElement.GetProperty("hits").GetProperty("hits").EnumerateArray())
      {
        long matching = hit.GetProperty("inner_hits").GetProperty(OpenSearchSearchService.MatchingPagesInnerHits)
          .GetProperty("hits").GetProperty("total").GetProperty("value").GetInt64();
        pages.Add(new PageHit(BundleId(hit), matching, hit.TryGetProperty("highlight", out _)));
      }

      return (document.RootElement.GetProperty("took").GetInt32(), pages);
    }
  }

  private static string BundleId(JsonElement hit) =>
    hit.GetProperty("_source").GetProperty(OpenSearchFields.BundleIdField).GetString() ?? throw new InvalidOperationException("A hit has a null bundle_id.");

  private static JsonObject Production(string text, IReadOnlyList<string> tokens, int rows, int matchingPages) =>
    PreviousRequests.BuildSearch(new SheetSearchRequest(text, 0, rows, SheetSearchFilters.None, MatchingPages: matchingPages), tokens);

  private static JsonObject MainQuery(JsonObject body) => body["query"]!["bool"]!.AsObject(); // Always set by the production requests.

  private static JsonObject DocType(string value) =>
    new() { ["term"] = new JsonObject { [BenchFields.DocType] = value } };

  // The words may be in the text of any page instead of one page's text.
  private static void SearchBundleText(JsonObject main)
  {
    if (main["must"]?["simple_query_string"]?["fields"] is not JsonArray fields)
    {
      return;
    }

    for (int i = 0; i < fields.Count; i++)
    {
      if (fields[i]?.GetValue<string>() == OpenSearchFields.PageTextField)
      {
        fields[i] = BenchFields.BundleText;
      }
    }
  }

  // Removes what counting sheets needed: the bundle cardinality under each bucket and the anchor sheet filter.
  private static void CountEntries(JsonObject aggregations)
  {
    foreach (KeyValuePair<string, JsonNode?> named in aggregations.ToList())
    {
      if (named.Value is not JsonObject aggregation)
      {
        continue;
      }

      if (aggregation.ContainsKey("cardinality"))
      {
        aggregations.Remove(named.Key);
        continue;
      }

      if (aggregation["filter"]?["bool"]?["filter"] is JsonArray filter)
      {
        foreach (JsonNode? anchor in filter.Where(f => f?["term"]?[BenchFields.BundleAnchor] is not null).ToList())
        {
          filter.Remove(anchor);
        }

        if (filter.Count == 0)
        {
          aggregation["filter"] = new JsonObject { ["match_all"] = new JsonObject() };
        }
      }

      if (aggregation["aggs"] is JsonObject children)
      {
        CountEntries(children);
        if (children.Count == 0)
        {
          aggregation.Remove("aggs");
        }
      }
    }
  }
}