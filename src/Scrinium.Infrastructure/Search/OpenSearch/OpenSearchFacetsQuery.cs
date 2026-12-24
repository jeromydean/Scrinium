using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Builds and reads the facets request (POC-6, SEARCH-4): a <c>size: 0</c> search whose query is the main query
/// and the access filter only. Each facet is a <c>filter</c> aggregation holding every request filter except the
/// facet's own, with its buckets under it, so picking an option keeps the other options' counts in that facet.
/// Every bucket counts distinct bundles (<c>cardinality</c> on <c>bundle_id</c>, threshold
/// <see cref="PrecisionThreshold"/>), so a bundle counts once under a value when any of its matching sheets has it.
/// Tags and uploaders list the top values by matching sheets, plus the selected values (and the caller) beyond them.
/// </summary>
/// <remarks>
/// Anchor sheets (slice 4): when <c>q</c> is blank and every clause of a facet's filter is bundle-level
/// (<see cref="SearchFilterKeys.IsBundleLevel"/>), every sheet of a bundle matches or none does, so the facet counts only
/// the bundle's anchor sheet (<c>bundle_anchor</c>) with a plain <c>doc_count</c> instead of the <c>cardinality</c>.
/// That applies to Document type, Tags and Routed to me. File type, Uploaded by and the histogram always count bundles:
/// their values belong to each sheet's own upload, and a bundle can hold several uploads.
/// </remarks>
public static class OpenSearchFacetsQuery
{
  /// <summary>The <c>precision_threshold</c> of each option's count: exact up to 3,000 bundles, within about 1% above.</summary>
  public const int PrecisionThreshold = 3_000;

  /// <summary>How many document types are counted: all of them.</summary>
  public const int DocumentTypeSize = 200;

  /// <summary>How many content types are counted: all of them.</summary>
  public const int FileTypeSize = 50;

  /// <summary>The aggregation of the document type facet.</summary>
  public const string DocumentTypesAggregation = "document_types";

  /// <summary>The aggregation of the file type facet.</summary>
  public const string FileTypesAggregation = "file_types";

  /// <summary>The aggregation of the tag facet.</summary>
  public const string TagsAggregation = "tags";

  /// <summary>The aggregation of the uploader facet.</summary>
  public const string UploadersAggregation = "uploaders";

  /// <summary>The aggregation of the uploads histogram.</summary>
  public const string UploadedAggregation = "uploaded";

  /// <summary>The aggregation of the "Routed to me" count.</summary>
  public const string RoutedToMeAggregation = "routed_to_me";

  private const string Bundles = "bundles";
  private const string Values = "values";
  private const string Missing = "none";
  private const string Top = "top";
  private const string Selected = "selected";
  private const string Histogram = "histogram";
  private const string DayFormat = "yyyy-MM-dd";

  /// <summary>
  /// Builds the <c>_search</c> body, or <c>null</c> when <paramref name="tokens"/> has no usable token (the
  /// counts must then be empty).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">A limit is below 1.</exception>
  public static JsonObject? Build(SheetFacetRequest request, IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(request);
    ArgumentNullException.ThrowIfNull(tokens);
    ArgumentNullException.ThrowIfNull(request.Filters);
    ArgumentNullException.ThrowIfNull(request.Histogram);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.TagLimit, 1);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.UploaderLimit, 1);

    JsonObject? accessFilter = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    IReadOnlyList<(SearchFilterKey Key, JsonObject Clause)> clauses = OpenSearchSearchService.BuildKeyedFilters(request.Filters, request.TimeZoneId);
    SheetSearchFilters filters = request.Filters;
    bool typeOnAnchors = CountsAnchors(request.Query, clauses, SearchFilterKey.DocumentType);
    bool tagsOnAnchors = CountsAnchors(request.Query, clauses, SearchFilterKey.Tags);

    JsonObject aggregations = new()
    {
      [DocumentTypesAggregation] = Facet(clauses, SearchFilterKey.DocumentType, null, typeOnAnchors, new JsonObject
      {
        [Values] = CountedTerms(OpenSearchFields.DocumentTypeField, DocumentTypeSize, typeOnAnchors),
        [Missing] = Counted(new JsonObject { ["missing"] = new JsonObject { ["field"] = OpenSearchFields.DocumentTypeField } }, typeOnAnchors),
      }),
      [FileTypesAggregation] = Facet(clauses, SearchFilterKey.FileType, null, false, new JsonObject
      {
        [Values] = CountedTerms(OpenSearchFields.ContentTypeField, FileTypeSize, false),
      }),
      [TagsAggregation] = Facet(clauses, SearchFilterKey.Tags, null, tagsOnAnchors, TopAndSelected(
        OpenSearchFields.TagsField,
        request.TagLimit,
        filters.TagIds.Select(t => t.ToString()),
        tagsOnAnchors)),
      [UploadersAggregation] = Facet(clauses, SearchFilterKey.UploadedBy, null, false, TopAndSelected(
        OpenSearchFields.UploadedByField,
        request.UploaderLimit,
        request.CallerPrincipalId is null ? filters.UploadedBy : filters.UploadedBy.Append(request.CallerPrincipalId),
        false)),
      [UploadedAggregation] = Facet(
        clauses,
        SearchFilterKey.Uploaded,
        OpenSearchSearchService.DayRange(OpenSearchFields.UploadedAtField, request.Histogram.From, request.Histogram.To, request.TimeZoneId),
        false,
        new JsonObject { [Histogram] = DateHistogram(request) }),
    };

    if (OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.TagsField, request.RoutedCountTagIds.Select(t => t.ToString())) is JsonObject routed)
    {
      // Its extra clause is a tags filter, bundle-level like its own.
      bool routedOnAnchors = CountsAnchors(request.Query, clauses, SearchFilterKey.RoutedToMe);
      aggregations[RoutedToMeAggregation] = Facet(clauses, SearchFilterKey.RoutedToMe, routed, routedOnAnchors, routedOnAnchors ? new JsonObject() : BundleCount());
    }

    return new JsonObject
    {
      ["size"] = 0,
      ["track_total_hits"] = false,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject
        {
          ["must"] = OpenSearchMainQuery.Build(request.Query),
          ["filter"] = new JsonArray(accessFilter),
        },
      },
      ["aggs"] = aggregations,
    };
  }

  /// <summary>
  /// Reads a facets response. Tags and uploaders list the top values, then the selected values beyond them, without
  /// duplicates; "No type" is the last document type. Missing aggregations read as no counts.
  /// </summary>
  /// <param name="json">The response body.</param>
  /// <param name="interval">The histogram's interval, from the request.</param>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  /// <exception cref="JsonException"><paramref name="json"/> isn't JSON.</exception>
  public static SheetFacetResult Parse(string json, HistogramInterval interval)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument document = JsonDocument.Parse(json))
    {
      JsonElement root = document.RootElement;
      root.TryGetProperty("aggregations", out JsonElement aggregations);

      List<FacetCount> documentTypes = ReadBuckets(Child(aggregations, DocumentTypesAggregation, Values));
      if (Child(aggregations, DocumentTypesAggregation, Missing) is JsonElement missing)
      {
        documentTypes.Add(new FacetCount(null, ReadBundles(missing)));
      }

      long? routedToMe = Child(aggregations, RoutedToMeAggregation) is JsonElement routed ? ReadBundles(routed) : null;

      return new SheetFacetResult(
        documentTypes,
        ReadBuckets(Child(aggregations, FileTypesAggregation, Values)),
        ReadTopAndSelected(Child(aggregations, TagsAggregation)),
        ReadTopAndSelected(Child(aggregations, UploadersAggregation)),
        routedToMe,
        new UploadHistogram(interval, ReadHistogram(Child(aggregations, UploadedAggregation, Histogram))))
      {
        TookMs = root.TryGetProperty("took", out JsonElement took) && took.ValueKind == JsonValueKind.Number ? took.GetInt64() : 0,
      };
    }
  }

  /// <summary>
  /// Whether the facet whose own filter is <paramref name="own"/> counts anchor sheets: <paramref name="query"/> is blank
  /// and every other clause is bundle-level, so each bundle matches with all its sheets or none.
  /// </summary>
  internal static bool CountsAnchors(string? query, IReadOnlyList<(SearchFilterKey Key, JsonObject Clause)> clauses, SearchFilterKey own) =>
    string.IsNullOrWhiteSpace(query) && clauses.All(c => c.Key == own || c.Key.IsBundleLevel());

  // A facet: every clause except its own (plus an extra one, e.g. the histogram span, and the anchor term when it
  // counts anchors), with the facet's buckets under it (no "aggs" when there are none: the filter's doc_count is the count).
  private static JsonObject Facet(IReadOnlyList<(SearchFilterKey Key, JsonObject Clause)> clauses, SearchFilterKey own, JsonObject? extra, bool onAnchors, JsonObject buckets)
  {
    JsonArray kept = new();
    foreach ((SearchFilterKey key, JsonObject clause) in clauses)
    {
      if (key != own)
      {
        kept.Add(clause.DeepClone());
      }
    }

    if (extra is not null)
    {
      kept.Add(extra);
    }

    if (onAnchors)
    {
      kept.Add(new JsonObject { ["term"] = new JsonObject { [OpenSearchFields.BundleAnchorField] = true } });
    }

    JsonObject filter = kept.Count == 0
      ? new JsonObject { ["match_all"] = new JsonObject() }
      : new JsonObject { ["bool"] = new JsonObject { ["filter"] = kept } };
    JsonObject facet = new() { ["filter"] = filter };
    if (buckets.Count > 0)
    {
      facet["aggs"] = buckets;
    }

    return facet;
  }

  private static JsonObject CountedTerms(string field, int size, bool onAnchors) =>
    Counted(new JsonObject { ["terms"] = new JsonObject { ["field"] = field, ["size"] = size } }, onAnchors);

  // Adds the bundle count under a bucket aggregation, unless it counts anchor sheets (then doc_count is the count).
  private static JsonObject Counted(JsonObject aggregation, bool onAnchors)
  {
    if (!onAnchors)
    {
      aggregation["aggs"] = BundleCount();
    }

    return aggregation;
  }

  // The top values by matching sheets (OpenSearch's default order: count, then value), each counted in bundles, and
  // the given values beyond them in a second terms with "include". Ordering by sheets, not by the bundle count, lets
  // OpenSearch count bundles only for the top values: at 1M sheets with 5,000 tags and 2,000 uploaders that took the
  // request from 286 to 134 ms p95 (POC-6 "Decided during build"). A long document weighs more in the choice of the
  // top values; the counts shown are still bundles.
  private static JsonObject TopAndSelected(string field, int limit, IEnumerable<string> selected, bool onAnchors)
  {
    JsonObject buckets = new()
    {
      [Top] = CountedTerms(field, limit, onAnchors),
    };

    List<string> values = selected.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).ToList();
    if (values.Count > 0)
    {
      JsonArray include = new();
      foreach (string value in values)
      {
        include.Add(value);
      }

      buckets[Selected] = Counted(new JsonObject { ["terms"] = new JsonObject { ["field"] = field, ["size"] = values.Count, ["include"] = include } }, onAnchors);
    }

    return buckets;
  }

  private static JsonObject DateHistogram(SheetFacetRequest request)
  {
    JsonObject histogram = new()
    {
      ["field"] = OpenSearchFields.UploadedAtField,
      ["calendar_interval"] = request.Histogram.Interval switch
      {
        HistogramInterval.Day => "day",
        HistogramInterval.Week => "week",
        HistogramInterval.Month => "month",
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.Histogram.Interval, "Unknown histogram interval."),
      },
      ["format"] = DayFormat,
      ["min_doc_count"] = 0,
      ["extended_bounds"] = new JsonObject
      {
        ["min"] = request.Histogram.From.ToString(DayFormat, CultureInfo.InvariantCulture),
        ["max"] = request.Histogram.To.ToString(DayFormat, CultureInfo.InvariantCulture),
      },
    };
    if (!OpenSearchSearchService.IsUtc(request.TimeZoneId))
    {
      histogram["time_zone"] = request.TimeZoneId;
    }

    return new JsonObject { ["date_histogram"] = histogram, ["aggs"] = BundleCount() };
  }

  private static JsonObject BundleCount() => new()
  {
    [Bundles] = new JsonObject
    {
      ["cardinality"] = new JsonObject
      {
        ["field"] = OpenSearchFields.BundleIdField,
        ["precision_threshold"] = PrecisionThreshold,
      },
    },
  };

  private static JsonElement? Child(JsonElement element, params string[] path)
  {
    JsonElement current = element;
    foreach (string name in path)
    {
      if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out JsonElement next))
      {
        return null;
      }

      current = next;
    }

    return current;
  }

  private static List<FacetCount> ReadTopAndSelected(JsonElement? facet)
  {
    List<FacetCount> counts = ReadBuckets(facet is JsonElement f ? Child(f, Top) : null);
    HashSet<string?> seen = counts.Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
    foreach (FacetCount selected in ReadBuckets(facet is JsonElement g ? Child(g, Selected) : null))
    {
      if (seen.Add(selected.Value))
      {
        counts.Add(selected);
      }
    }

    return counts;
  }

  // "buckets": [ { "key": "x", "doc_count": 3, "bundles": { "value": 2 } } ]
  private static List<FacetCount> ReadBuckets(JsonElement? terms)
  {
    List<FacetCount> counts = [];
    if (terms is not JsonElement element || Child(element, "buckets") is not JsonElement buckets || buckets.ValueKind != JsonValueKind.Array)
    {
      return counts;
    }

    foreach (JsonElement bucket in buckets.EnumerateArray())
    {
      if (bucket.TryGetProperty("key", out JsonElement key))
      {
        counts.Add(new FacetCount(key.ValueKind == JsonValueKind.String ? key.GetString() : key.ToString(), ReadBundles(bucket)));
      }
    }

    return counts;
  }

  private static List<HistogramBucket> ReadHistogram(JsonElement? histogram)
  {
    List<HistogramBucket> buckets = [];
    if (histogram is not JsonElement element || Child(element, "buckets") is not JsonElement array || array.ValueKind != JsonValueKind.Array)
    {
      return buckets;
    }

    foreach (JsonElement bucket in array.EnumerateArray())
    {
      if (bucket.TryGetProperty("key_as_string", out JsonElement key)
        && DateOnly.TryParseExact(key.GetString(), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly start))
      {
        buckets.Add(new HistogramBucket(start, ReadBundles(bucket)));
      }
    }

    return buckets;
  }

  // The bundle count when the bucket has one, otherwise its doc_count (a facet counted on anchor sheets).
  private static long ReadBundles(JsonElement bucket)
  {
    if (bucket.TryGetProperty(Bundles, out JsonElement bundles))
    {
      return bundles.TryGetProperty("value", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;
    }

    return bucket.TryGetProperty("doc_count", out JsonElement count) && count.ValueKind == JsonValueKind.Number ? count.GetInt64() : 0;
  }
}