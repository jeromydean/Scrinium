using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Indexing;

namespace Scrinium.SearchBenchmark.Engines;

/// <summary>
/// The requests production sent before SEARCH-24, which its benchmark measured as "today": a search and facets on the
/// sheets, with the bundles counted by <c>cardinality</c> or on anchor sheets. Production no longer has them, so they are
/// kept here, made from today's requests by putting back what changed.
/// </summary>
public static class PreviousRequests
{
  private const string Bundles = "bundles";

  private const int FacetPrecisionThreshold = 3_000;

  // The filters of fields that are the same on every sheet of a bundle, so its anchor sheet stood for it.
  private static readonly string[] BundleLevelFields = [OpenSearchFields.DocumentTypeField, OpenSearchFields.TagsField, OpenSearchFields.DocNumberField];

  // WORK-1's fields, added later.
  private static readonly string[] LaterHitFields =
    [OpenSearchFields.StatusField, OpenSearchFields.AssignedToField, OpenSearchFields.DocumentDateField, OpenSearchFields.DueDateField, OpenSearchFields.ExpiresDateField];

  /// <summary>The search on the sheets: every word on one page, the bundles by <c>collapse</c>, every matching sheet counted.</summary>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  public static JsonObject BuildSearch(SheetSearchRequest request, IReadOnlyList<string> tokens)
  {
    JsonObject body = OpenSearchSearchService.BuildSheetSearchBody(request, tokens)
      ?? throw new ArgumentException("A generated user has no tokens.", nameof(tokens));
    RemoveKindFilter(body);
    body["track_total_hits"] = true;
    body["_source"]!.AsArray().RemoveAll(f => LaterHitFields.Contains(f?.GetValue<string>())); // The production request always sets it.
    return body;
  }

  /// <summary>
  /// The facets on the sheets: each bucket with a <c>cardinality</c> on <c>bundle_id</c>, except document types and tags of a
  /// blank search whose other filters are bundle-level, which counted anchor sheets.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
  /// <exception cref="ArgumentException">There are no usable tokens.</exception>
  public static JsonObject BuildFacets(SheetFacetRequest request, IReadOnlyList<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(request);
    JsonObject body = OpenSearchFacetsQuery.Build(request, tokens) ?? throw new ArgumentException("A generated user has no tokens.", nameof(tokens));
    RemoveKindFilter(body);

    // The production request always sets the parts read here.
    if (body["query"]!["bool"]!["must"]!["simple_query_string"]?["fields"] is JsonArray fields)
    {
      for (int i = 0; i < fields.Count; i++)
      {
        if (fields[i]?.GetValue<string>() == OpenSearchFields.BundleTextField)
        {
          fields[i] = OpenSearchFields.PageTextField;
        }
      }
    }

    JsonObject aggregations = body["aggs"]!.AsObject();
    aggregations.Remove(OpenSearchFacetsQuery.FileTypeGroupsAggregation); // Added later, by UI-46.
    aggregations.Remove(OpenSearchFacetsQuery.AuthorsAggregation);
    aggregations.Remove(OpenSearchFacetsQuery.StatusesAggregation); // This and the next: WORK-1.
    aggregations.Remove(OpenSearchFacetsQuery.AssigneesAggregation);
    aggregations.Remove(OpenSearchFacetsQuery.UntaggedAggregation); // SEARCH-23.
    aggregations[OpenSearchFacetsQuery.UploadedAggregation]!["aggs"]!["histogram"]!["date_histogram"]!.AsObject().Remove("hard_bounds");
    foreach (KeyValuePair<string, JsonNode?> facet in aggregations.ToList())
    {
      JsonObject aggregation = facet.Value!.AsObject();
      bool isBundleLevel = facet.Key is OpenSearchFacetsQuery.DocumentTypesAggregation or OpenSearchFacetsQuery.TagsAggregation;
      if (isBundleLevel && string.IsNullOrWhiteSpace(request.Query) && AddAnchorFilter(aggregation))
      {
        continue;
      }

      foreach (KeyValuePair<string, JsonNode?> buckets in aggregation["aggs"]!.AsObject().ToList())
      {
        buckets.Value!["aggs"] = new JsonObject
        {
          [Bundles] = new JsonObject
          {
            ["cardinality"] = new JsonObject { ["field"] = OpenSearchFields.BundleIdField, ["precision_threshold"] = FacetPrecisionThreshold },
          },
        };
      }
    }

    return body;
  }

  /// <summary>Reads the facets answer: a bucket with a bundle <c>cardinality</c> counts that, not its sheets.</summary>
  /// <exception cref="ArgumentException"><paramref name="json"/> isn't a JSON object.</exception>
  public static SheetFacetResult ParseFacets(string json, HistogramInterval interval)
  {
    JsonNode root = JsonNode.Parse(json) ?? throw new ArgumentException("The facets answer is empty.", nameof(json));
    CountBundles(root);
    return OpenSearchFacetsQuery.Parse(root.ToJsonString(), interval);
  }

  private static void CountBundles(JsonNode? node)
  {
    if (node is JsonArray array)
    {
      foreach (JsonNode? item in array)
      {
        CountBundles(item);
      }
    }
    else if (node is JsonObject element)
    {
      if (element[Bundles]?["value"] is JsonNode count)
      {
        element["doc_count"] = count.DeepClone();
      }

      foreach (KeyValuePair<string, JsonNode?> child in element.ToList())
      {
        CountBundles(child.Value);
      }
    }
  }

  // Adds the anchor term when every other filter is bundle-level; false when a filter can split a bundle.
  private static bool AddAnchorFilter(JsonObject aggregation)
  {
    JsonArray? filters = aggregation["filter"]?["bool"]?["filter"]?.AsArray();
    if (filters is not null && !filters.All(f => f?["terms"] is JsonObject terms && BundleLevelFields.Any(terms.ContainsKey)))
    {
      return false;
    }

    JsonObject anchor = new() { ["term"] = new JsonObject { [BenchFields.BundleAnchor] = true } };
    if (filters is null)
    {
      aggregation["filter"] = new JsonObject { ["bool"] = new JsonObject { ["filter"] = new JsonArray(anchor) } };
    }
    else
    {
      filters.Add(anchor);
    }

    return true;
  }

  private static void RemoveKindFilter(JsonObject body)
  {
    JsonArray filters = body["query"]!["bool"]!["filter"]!.AsArray(); // Always set by the production requests.
    foreach (JsonNode? kind in filters.Where(f => f?["term"]?[OpenSearchFields.EntryKindField] is not null).ToList())
    {
      filters.Remove(kind);
    }
  }
}