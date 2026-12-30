using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Builds and reads the facets request (POC-6, SEARCH-4): a <c>size: 0</c> search of the bundles' entries (SEARCH-24) whose query is
/// the search's own words, access filter and the filters every facet keeps: those that aren't a facet, and the values left out
/// (SEARCH-23). Each facet is a <c>filter</c> aggregation holding the remaining filters except the facet's own, with its buckets
/// under it, so picking an option keeps the other options' counts in that facet. Tags that must all be there narrow their own facet too.
/// There is one entry per bundle, so a bucket's <c>doc_count</c> is its number of bundles; a bundle counts once under each value any
/// of its files or uploads has. Tags, uploaders and authors list the top values, plus the selected values (and the caller) beyond them.
/// </summary>
public static class OpenSearchFacetsQuery
{
  /// <summary>How many document types are counted: all of them.</summary>
  public const int DocumentTypeSize = 200;

  /// <summary>How many content types are counted: all of them.</summary>
  public const int FileTypeSize = 50;

  /// <summary>The aggregation of the document type facet.</summary>
  public const string DocumentTypesAggregation = "document_types";

  /// <summary>The aggregation of the file type facet.</summary>
  public const string FileTypesAggregation = "file_types";

  /// <summary>The aggregation of the file type groups (UI-46).</summary>
  public const string FileTypeGroupsAggregation = "file_type_groups";

  /// <summary>The aggregation of the author facet (UI-46).</summary>
  public const string AuthorsAggregation = "authors";

  /// <summary>The aggregation of the tag facet.</summary>
  public const string TagsAggregation = "tags";

  /// <summary>The aggregation of the "No tags" count (SEARCH-23).</summary>
  public const string UntaggedAggregation = "untagged";

  /// <summary>The aggregation of the uploader facet.</summary>
  public const string UploadersAggregation = "uploaders";

  /// <summary>The aggregation of the uploads histogram.</summary>
  public const string UploadedAggregation = "uploaded";

  /// <summary>The aggregation of the "Routed to me" count.</summary>
  public const string RoutedToMeAggregation = "routed_to_me";

  /// <summary>How many statuses are counted: all of them (100 active ones, and archived ones on documents).</summary>
  public const int StatusSize = 1000;

  /// <summary>The aggregation of the status facet (WORK-1).</summary>
  public const string StatusesAggregation = "statuses";

  /// <summary>The aggregation of the assignee facet (WORK-1).</summary>
  public const string AssigneesAggregation = "assignees";

  /// <summary>The aggregation of the document date choices (WORK-1).</summary>
  public const string DocumentDatesAggregation = "document_dates";

  /// <summary>The aggregation of the due date choices (WORK-1).</summary>
  public const string DueDatesAggregation = "due_dates";

  /// <summary>The aggregation of the expiry date choices (WORK-1).</summary>
  public const string ExpiresDatesAggregation = "expires_dates";

  private const string Values = "values";
  private const string Missing = "none";
  private const string Top = "top";
  private const string Selected = "selected";
  private const string Histogram = "histogram";
  private const string DayFormat = "yyyy-MM-dd";

  // The authors are the "author=<name>" pairs of file_meta, so they need no field of their own.
  private static readonly string AuthorPrefix = MetadataPairs.Encode(FileMetadataKeys.Author, string.Empty);

  /// <summary>The <c>file_meta</c> values of the given author names; blank names are left out.</summary>
  internal static IEnumerable<string> AuthorPairs(IEnumerable<string> names) =>
    names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => MetadataPairs.Encode(FileMetadataKeys.Author, n));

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
    ArgumentOutOfRangeException.ThrowIfLessThan(request.AuthorLimit, 1);
    ArgumentOutOfRangeException.ThrowIfLessThan(request.AssigneeLimit, 1);

    JsonObject? accessFilter = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens);
    if (accessFilter is null)
    {
      return null;
    }

    // What every facet keeps goes into the main query, where it runs once instead of once per aggregation.
    JsonArray shared = new(accessFilter, OpenSearchBundleQuery.KindFilter(OpenSearchFields.EntryKindBundle));
    List<(SearchFilterKey Key, JsonObject Clause)> clauses = [];
    foreach ((SearchFilterKey key, JsonObject clause) in OpenSearchSearchService.BuildKeyedFilters(request.Filters, request.TimeZoneId, request.Work))
    {
      if (key is SearchFilterKey.Other or SearchFilterKey.Excluded)
      {
        shared.Add(clause);
      }
      else
      {
        clauses.Add((key, clause));
      }
    }

    SheetSearchFilters filters = request.Filters;
    JsonObject aggregations = new()
    {
      [DocumentTypesAggregation] = Facet(clauses, [SearchFilterKey.DocumentType], null, new JsonObject
      {
        [Values] = Terms(OpenSearchFields.DocumentTypeField, DocumentTypeSize),
        [Missing] = new JsonObject { ["missing"] = new JsonObject { ["field"] = OpenSearchFields.DocumentTypeField } },
      }),
      [FileTypesAggregation] = Facet(clauses, [SearchFilterKey.FileType], null, new JsonObject
      {
        [Values] = Terms(OpenSearchFields.ContentTypeField, FileTypeSize),
      }),
      [FileTypeGroupsAggregation] = Facet(clauses, [SearchFilterKey.FileType], null, new JsonObject { [Values] = FileTypeGroups() }),
      [AuthorsAggregation] = Facet(clauses, [SearchFilterKey.Author], null, TopAndSelected(
        OpenSearchFields.FileMetaField,
        request.AuthorLimit,
        AuthorPairs(filters.AuthorNames),
        AuthorPrefix + ".*")),
      [TagsAggregation] = Facet(clauses, [SearchFilterKey.Tags], null, TopAndSelected(
        OpenSearchFields.TagsField,
        request.TagLimit,
        filters.TagIds.Select(t => t.ToString()))),
      [UntaggedAggregation] = Facet(clauses, [SearchFilterKey.Tags, SearchFilterKey.RequiredTags], OpenSearchWorkFilters.Missing(OpenSearchFields.TagsField), new JsonObject()),
      [UploadersAggregation] = Facet(clauses, [SearchFilterKey.UploadedBy], null, TopAndSelected(
        OpenSearchFields.UploadedByField,
        request.UploaderLimit,
        request.CallerPrincipalId is null ? filters.UploadedBy : filters.UploadedBy.Append(request.CallerPrincipalId))),
      [UploadedAggregation] = Facet(
        clauses,
        [SearchFilterKey.Uploaded],
        OpenSearchSearchService.DayRange(OpenSearchFields.UploadedAtField, request.Histogram.From, request.Histogram.To, request.TimeZoneId),
        new JsonObject { [Histogram] = DateHistogram(request) }),
      [StatusesAggregation] = Facet(clauses, [SearchFilterKey.Status], null, new JsonObject
      {
        [Values] = Terms(OpenSearchFields.StatusField, StatusSize),
        [Missing] = new JsonObject { ["missing"] = new JsonObject { ["field"] = OpenSearchFields.StatusField } },
      }),
      [AssigneesAggregation] = Facet(clauses, [SearchFilterKey.AssignedTo], null, Assignees(request)),
    };

    if (request.Work is not null)
    {
      aggregations[DocumentDatesAggregation] = Facet(clauses, [SearchFilterKey.DocumentDate], null, Choices(OpenSearchFields.DocumentDateField, DayChoices.DocumentDate, request.Work));
      aggregations[DueDatesAggregation] = Facet(clauses, [SearchFilterKey.Due], null, Choices(OpenSearchFields.DueDateField, DayChoices.Due, request.Work));
      aggregations[ExpiresDatesAggregation] = Facet(clauses, [SearchFilterKey.Expires], null, Choices(OpenSearchFields.ExpiresDateField, DayChoices.Expires, request.Work));
    }

    if (OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.TagsField, request.RoutedCountTagIds.Select(t => t.ToString())) is JsonObject routed)
    {
      aggregations[RoutedToMeAggregation] = Facet(clauses, [SearchFilterKey.RoutedToMe], routed, new JsonObject());
    }

    return new JsonObject
    {
      ["size"] = 0,
      ["track_total_hits"] = false,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject
        {
          ["must"] = OpenSearchMainQuery.Build(request.Query, OpenSearchFields.BundleTextField),
          ["filter"] = shared,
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

      List<FacetCount> documentTypes = WithMissing(ReadBuckets(Child(aggregations, DocumentTypesAggregation, Values)), Child(aggregations, DocumentTypesAggregation, Missing));

      long? routedToMe = Child(aggregations, RoutedToMeAggregation) is JsonElement routed ? ReadBundles(routed) : null;

      return new SheetFacetResult(
        documentTypes,
        ReadBuckets(Child(aggregations, FileTypesAggregation, Values)),
        ReadTopAndSelected(Child(aggregations, TagsAggregation)),
        ReadTopAndSelected(Child(aggregations, UploadersAggregation)),
        routedToMe,
        new UploadHistogram(interval, ReadHistogram(Child(aggregations, UploadedAggregation, Histogram))))
      {
        FileTypeGroups = ReadNamedFilters(Child(aggregations, FileTypeGroupsAggregation, Values)),
        Authors = ReadTopAndSelected(Child(aggregations, AuthorsAggregation)).Select(c => c with { Value = c.Value?[AuthorPrefix.Length..] }).ToList(),
        Statuses = WithMissing(ReadBuckets(Child(aggregations, StatusesAggregation, Values)), Child(aggregations, StatusesAggregation, Missing)),
        Assignees = WithMissing(ReadTopAndSelected(Child(aggregations, AssigneesAggregation)), Child(aggregations, AssigneesAggregation, Missing)),
        DocumentDates = ReadNamedFilters(Child(aggregations, DocumentDatesAggregation, Values)),
        DueDates = ReadNamedFilters(Child(aggregations, DueDatesAggregation, Values)),
        ExpiresDates = ReadNamedFilters(Child(aggregations, ExpiresDatesAggregation, Values)),
        Untagged = Child(aggregations, UntaggedAggregation) is JsonElement untagged ? ReadBundles(untagged) : 0,
        TookMs = root.TryGetProperty("took", out JsonElement took) && took.ValueKind == JsonValueKind.Number ? took.GetInt64() : 0,
      };
    }
  }

  // A facet: every clause except its own keys' (plus an extra one, e.g. the histogram span), with the facet's buckets under it (no "aggs" when there are none: the filter's doc_count is the count).
  private static JsonObject Facet(IReadOnlyList<(SearchFilterKey Key, JsonObject Clause)> clauses, IReadOnlyCollection<SearchFilterKey> own, JsonObject? extra, JsonObject buckets)
  {
    JsonArray kept = new();
    foreach ((SearchFilterKey key, JsonObject clause) in clauses)
    {
      if (!own.Contains(key))
      {
        kept.Add(clause.DeepClone());
      }
    }

    if (extra is not null)
    {
      kept.Add(extra);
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

  // One named filter per group: each counts a bundle once, however many of the group's types it has.
  private static JsonObject FileTypeGroups()
  {
    JsonObject groups = new();
    foreach (FileTypeGroup group in ContentTypes.Groups)
    {
      groups[group.Key] = OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.ContentTypeField, group.ContentTypes);
    }

    return new JsonObject { ["filters"] = new JsonObject { ["filters"] = groups } };
  }

  // The top assignees, with the selected ones, the caller and the caller's groups beyond them, and those without one.
  private static JsonObject Assignees(SheetFacetRequest request)
  {
    IEnumerable<string> selected = request.Filters.AssignedToIds.Concat(request.CallerGroupIds).Select(id => id.ToString());
    JsonObject buckets = TopAndSelected(
      OpenSearchFields.AssignedToField,
      request.AssigneeLimit,
      request.CallerPrincipalId is null ? selected : selected.Append(request.CallerPrincipalId));
    buckets[Missing] = new JsonObject { ["missing"] = new JsonObject { ["field"] = OpenSearchFields.AssignedToField } };
    return buckets;
  }

  // One named filter per choice; the choices overlap ("Today" is in "Next 7 days").
  private static JsonObject Choices(string field, IReadOnlyList<DayChoice> choices, SearchWorkContext work)
  {
    JsonObject filters = new();
    foreach (DayChoice choice in choices)
    {
      filters[DayChoices.NameOf(choice)] = OpenSearchWorkFilters.Choice(field, choice, work);
    }

    return new JsonObject { [Values] = new JsonObject { ["filters"] = new JsonObject { ["filters"] = filters } } };
  }

  // The bundles without a value count last, as a null value.
  private static List<FacetCount> WithMissing(List<FacetCount> counts, JsonElement? missing)
  {
    if (missing is JsonElement element)
    {
      counts.Add(new FacetCount(null, ReadBundles(element)));
    }

    return counts;
  }

  private static JsonObject Terms(string field, int size) =>
    new() { ["terms"] = new JsonObject { ["field"] = field, ["size"] = size } };

  // The most used values (OpenSearch's default order: count, then value), and the given values beyond them in a second terms
  // with "include". A pattern limits the most used values to those it matches.
  private static JsonObject TopAndSelected(string field, int limit, IEnumerable<string> selected, string? pattern = null)
  {
    JsonObject top = new() { ["field"] = field, ["size"] = limit };
    if (pattern is not null)
    {
      top["include"] = pattern;
    }

    JsonObject buckets = new()
    {
      [Top] = new JsonObject { ["terms"] = top },
    };

    List<string> values = selected.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).ToList();
    if (values.Count > 0)
    {
      JsonArray include = new();
      foreach (string value in values)
      {
        include.Add(value);
      }

      buckets[Selected] = new JsonObject { ["terms"] = new JsonObject { ["field"] = field, ["size"] = values.Count, ["include"] = include } };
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

    // An entry has the dates of all its uploads; those outside the span get no bar. The last bound is exclusive.
    JsonObject hardBounds = new() { ["min"] = request.Histogram.From.ToString(DayFormat, CultureInfo.InvariantCulture) };
    if (request.Histogram.To < DateOnly.MaxValue)
    {
      hardBounds["max"] = request.Histogram.To.AddDays(1).ToString(DayFormat, CultureInfo.InvariantCulture);
    }

    histogram["hard_bounds"] = hardBounds;
    if (!OpenSearchSearchService.IsUtc(request.TimeZoneId))
    {
      histogram["time_zone"] = request.TimeZoneId;
    }

    return new JsonObject { ["date_histogram"] = histogram };
  }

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

  // "buckets": { "word": { "doc_count": 3 } }
  private static List<FacetCount> ReadNamedFilters(JsonElement? filters) =>
    filters is JsonElement element && Child(element, "buckets") is JsonElement buckets && buckets.ValueKind == JsonValueKind.Object
      ? buckets.EnumerateObject().Select(b => new FacetCount(b.Name, ReadBundles(b.Value))).ToList()
      : [];

  // "buckets": [ { "key": "x", "doc_count": 3 } ]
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

  // One entry per bundle, so the bucket's doc_count is its number of bundles.
  private static long ReadBundles(JsonElement bucket) =>
    bucket.TryGetProperty("doc_count", out JsonElement count) && count.ValueKind == JsonValueKind.Number ? count.GetInt64() : 0;
}