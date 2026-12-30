using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Primitives;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Reads and checks the query parameters of <c>GET /api/search</c>: <c>q</c>, <c>offset</c>,
/// <c>limit</c>, <c>sort</c>, <c>pages</c>, <c>scope</c>, <c>tz</c> (SEARCH-6, see <see cref="TimeZoneParameter"/>) and the structured
/// filters (including POC-5's repeatable <c>documentType</c> and <c>tag</c>, WORK-1's status, assignee and date filters, and the
/// <c>exclude…</c> twins of SEARCH-23). Pure: no HTTP, so it's tested directly. Unknown
/// parameters are ignored; a blank value counts as not given. Pass the parameters with case-insensitive
/// keys, as ASP.NET Core reads them.
/// </summary>
public static class SearchRequestParser
{
  /// <summary>The page size when <c>limit</c> is not given.</summary>
  public const int DefaultLimit = 20;

  /// <summary>The largest allowed <c>limit</c>.</summary>
  public const int MaxLimit = 100;

  /// <summary>The largest allowed <c>offset</c>; a search gets slower the deeper a page is, and the index refuses pages past its <c>max_result_window</c> (10,100).</summary>
  public const int MaxOffset = 10_000;

  /// <summary>The longest allowed <c>q</c>, in characters.</summary>
  public const int MaxQueryLength = 500;

  /// <summary>
  /// The most whitespace-separated words allowed in <c>q</c>. Each word becomes one clause per search
  /// field, and the index's total clause limit (<c>indices.query.bool.max_clause_count</c>) counts them all.
  /// </summary>
  public const int MaxQueryWords = 64;

  /// <summary>How many matching pages per hit are returned when <c>pages</c> is not given.</summary>
  public const int DefaultMatchingPages = 20;

  /// <summary>
  /// The largest allowed <c>pages</c>: the viewer asks for one document's matching pages with it. The
  /// index allows as many (<c>OpenSearchMapping.MaxInnerResultWindow</c>).
  /// </summary>
  public const int MaxMatchingPages = 1000;

  /// <summary>The most values a repeatable filter parameter may have.</summary>
  public const int MaxValuesPerParameter = 20;

  /// <summary>The longest allowed filter value, in characters.</summary>
  public const int MaxValueLength = 200;

  /// <summary>The <c>sort</c> values and the order each one means.</summary>
  public static IReadOnlyDictionary<string, SearchSort> SortValues { get; } = new Dictionary<string, SearchSort>(StringComparer.OrdinalIgnoreCase)
  {
    ["relevance"] = SearchSort.Relevance,
    ["uploaded_desc"] = SearchSort.UploadedNewest,
    ["uploaded_asc"] = SearchSort.UploadedOldest,
    ["doc_number_asc"] = SearchSort.DocumentNumberAscending,
    ["doc_number_desc"] = SearchSort.DocumentNumberDescending,
    ["title_asc"] = SearchSort.TitleAscending,
    ["title_desc"] = SearchSort.TitleDescending,
    ["author_asc"] = SearchSort.AuthorAscending,
    ["author_desc"] = SearchSort.AuthorDescending,
    ["pages_asc"] = SearchSort.PagesAscending,
    ["pages_desc"] = SearchSort.PagesDescending,
    ["file_type_asc"] = SearchSort.FileTypeAscending,
    ["file_type_desc"] = SearchSort.FileTypeDescending,
    ["due_asc"] = SearchSort.DueAscending,
    ["due_desc"] = SearchSort.DueDescending,
    ["document_date_asc"] = SearchSort.DocumentDateAscending,
    ["document_date_desc"] = SearchSort.DocumentDateDescending,
  };

  /// <summary>The error for an unknown <c>sort</c> value.</summary>
  public const string SortError = "sort must be one of relevance, uploaded_desc, uploaded_asc, doc_number_asc, doc_number_desc, title_asc, title_desc, author_asc, author_desc, pages_asc, pages_desc, file_type_asc, file_type_desc, due_asc, due_desc, document_date_asc or document_date_desc.";

  /// <summary>The error for a <c>routedToMe</c> that isn't true or false.</summary>
  public const string RoutedToMeError = "routedToMe must be true or false.";

  /// <summary>The <c>scope</c> value of a normal search: the words may be on different pages of a document. The default.</summary>
  public const string DocumentScope = "document";

  /// <summary>The <c>scope</c> value that wants every word on one page (finding inside an open document).</summary>
  public const string PageScope = "page";

  /// <summary>The error for an unknown <c>scope</c> value.</summary>
  public const string ScopeError = "scope must be document or page.";

  /// <summary>The longest <c>authorName</c> value: the longest author the index can hold.</summary>
  public const int MaxAuthorNameLength = FileMetadataPolicy.MaxValueLength;

  private const string DateFormat = "yyyy-MM-dd";

  /// <summary>The <c>documentType</c>, <c>tag</c>, <c>status</c>, <c>assignedTo</c> and date value that matches documents without one.</summary>
  public const string None = "none";

  /// <summary>The error for an unknown <c>tagMode</c>.</summary>
  public const string TagModeError = "tagMode must be any or all.";

  /// <summary>The error for "No tags" together with tags that must all be there: nothing could match.</summary>
  public const string NoTagsWithAllError = "tag=none can't be combined with other tags when tagMode is all.";

  /// <summary>The error for an unknown <c>statusCategory</c>.</summary>
  public const string StatusCategoryError = "statusCategory must be new, in_progress, done or canceled.";

  /// <summary>The error for an unknown <c>excludeStatusCategory</c>.</summary>
  public const string ExcludeStatusCategoryError = "excludeStatusCategory must be new, in_progress, done or canceled.";

  /// <summary>Parses the parameters into a request, or explains the first problem found.</summary>
  /// <param name="query">The request's query parameters.</param>
  /// <param name="request">The parsed request, when valid.</param>
  /// <param name="errorMessage">A message for a 400 response, when invalid.</param>
  /// <returns><c>true</c> when the parameters are valid.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
  public static bool TryParse(
    IReadOnlyDictionary<string, StringValues> query,
    [NotNullWhen(true)] out SheetSearchRequest? request,
    [NotNullWhen(false)] out string? errorMessage)
  {
    ArgumentNullException.ThrowIfNull(query);
    request = null;
    errorMessage = null;
    Reader reader = new(query);

    string q = reader.Single("q") ?? string.Empty;
    if (q.Length > MaxQueryLength)
    {
      reader.Fail($"q cannot be longer than {MaxQueryLength} characters.");
    }
    else if (q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaxQueryWords)
    {
      reader.Fail($"q can have at most {MaxQueryWords} words.");
    }

    int offset = reader.Int("offset", 0, 0, MaxOffset);
    int limit = reader.Int("limit", DefaultLimit, 1, MaxLimit);
    int matchingPages = reader.Int("pages", DefaultMatchingPages, 0, MaxMatchingPages);
    SearchSort sort = SearchSort.Relevance;
    string? sortText = reader.Single("sort");
    if (sortText is not null && !SortValues.TryGetValue(sortText, out sort))
    {
      reader.Fail(SortError);
    }

    string scope = reader.Single("scope") ?? DocumentScope;
    bool withinOnePage = string.Equals(scope, PageScope, StringComparison.OrdinalIgnoreCase);
    if (!withinOnePage && !string.Equals(scope, DocumentScope, StringComparison.OrdinalIgnoreCase))
    {
      reader.Fail(ScopeError);
    }

    SheetSearchExclusions picked = ParseValues(reader, twin => twin);
    SheetSearchFilters filters = new()
    {
      DocumentNumbers = reader.Many("documentNumber", (name, value) => ParseDocumentNumber(reader, name, value)),
      ContentTypes = picked.ContentTypes,
      FileName = reader.Words("fileName"),
      Author = reader.Words("author"),
      AuthorNames = picked.AuthorNames,
      CreatedFrom = reader.Date("createdFrom"),
      CreatedTo = reader.Date("createdTo"),
      UploadedFrom = reader.Date("uploadedFrom"),
      UploadedTo = reader.Date("uploadedTo"),
      UploadedBy = picked.UploadedBy,
      FileMeta = reader.Many("fileMeta", (name, value) => ParsePair(reader, name, value)),
      DocumentTypeIds = picked.DocumentTypeIds,
      IncludeUntyped = picked.Untyped,
      TagIds = picked.TagIds,
      IncludeUntagged = picked.Untagged,
      TagMode = ParseTagMode(reader),
      RoutedToMe = ParseRoutedToMe(reader),
      StatusIds = picked.StatusIds,
      IncludeNoStatus = picked.NoStatus,
      StatusCategories = picked.StatusCategories,
      AssignedToIds = picked.AssignedToIds,
      IncludeUnassigned = picked.Unassigned,
      Excluded = ParseValues(reader, ExcludeName),
      DocumentDate = ParseDays(reader, "documentDate", DayChoices.DocumentDate),
      Due = ParseDays(reader, "due", DayChoices.Due),
      Expires = ParseDays(reader, "expires", DayChoices.Expires),
    };

    if (filters is { TagMode: TagMatchMode.All, IncludeUntagged: true, TagIds.Count: > 0 })
    {
      reader.Fail(NoTagsWithAllError);
    }

    reader.CheckOrder("createdFrom", filters.CreatedFrom, "createdTo", filters.CreatedTo);
    reader.CheckOrder("uploadedFrom", filters.UploadedFrom, "uploadedTo", filters.UploadedTo);
    string timeZoneId = TimeZoneParameter.UtcId;
    if (reader.Single("tz") is string tz)
    {
      if (TimeZoneParameter.TryParse(tz, out _, out string? ianaId))
      {
        timeZoneId = ianaId;
      }
      else
      {
        reader.Fail(TimeZoneParameter.BadTimeZoneDetail);
      }
    }

    if (reader.Error is not null)
    {
      errorMessage = reader.Error;
      return false;
    }

    request = new SheetSearchRequest(q, offset, limit, filters, sort, matchingPages) { TimeZoneId = timeZoneId, WithinOnePage = withinOnePage };
    return true;
  }

  /// <summary>How many tags, uploaders, authors and assignees <c>GET /api/search/facets</c> counts when the limit isn't given.</summary>
  public const int DefaultFacetLimit = 10;

  /// <summary>The largest allowed <c>tagLimit</c>, <c>uploaderLimit</c>, <c>authorLimit</c> and <c>assigneeLimit</c>.</summary>
  public const int MaxFacetLimit = 200;

  /// <summary>
  /// Reads <c>GET /api/search/facets</c>' own parameters, <c>tagLimit</c>, <c>uploaderLimit</c>, <c>authorLimit</c> and <c>assigneeLimit</c> (1 to
  /// <see cref="MaxFacetLimit"/>, default <see cref="DefaultFacetLimit"/>); the rest is <see cref="TryParse"/>'s.
  /// </summary>
  /// <param name="query">The request's query parameters.</param>
  /// <param name="tagLimit">How many tags to count.</param>
  /// <param name="uploaderLimit">How many uploaders to count.</param>
  /// <param name="authorLimit">How many authors to count.</param>
  /// <param name="assigneeLimit">How many assignees to count.</param>
  /// <param name="errorMessage">A message for a 400 response, when invalid.</param>
  /// <returns><c>true</c> when the parameters are valid.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
  public static bool TryParseFacetLimits(
    IReadOnlyDictionary<string, StringValues> query,
    out int tagLimit,
    out int uploaderLimit,
    out int authorLimit,
    out int assigneeLimit,
    [NotNullWhen(false)] out string? errorMessage)
  {
    ArgumentNullException.ThrowIfNull(query);
    Reader reader = new(query);
    tagLimit = reader.Int("tagLimit", DefaultFacetLimit, 1, MaxFacetLimit);
    uploaderLimit = reader.Int("uploaderLimit", DefaultFacetLimit, 1, MaxFacetLimit);
    authorLimit = reader.Int("authorLimit", DefaultFacetLimit, 1, MaxFacetLimit);
    assigneeLimit = reader.Int("assigneeLimit", DefaultFacetLimit, 1, MaxFacetLimit);
    errorMessage = reader.Error;
    return errorMessage is null;
  }

  // The seven filters with a list of values, under their own names (the picked values) or their twins' (those left out).
  private static SheetSearchExclusions ParseValues(Reader reader, Func<string, string> nameOf)
  {
    (IReadOnlyList<Guid> typeIds, bool untyped) = ParseIdsOrNone(reader, nameOf("documentType"));
    (IReadOnlyList<Guid> tagIds, bool untagged) = ParseIdsOrNone(reader, nameOf("tag"));
    (IReadOnlyList<Guid> statusIds, bool noStatus) = ParseIdsOrNone(reader, nameOf("status"));
    (IReadOnlyList<Guid> assigneeIds, bool unassigned) = ParseIdsOrNone(reader, nameOf("assignedTo"));
    return new SheetSearchExclusions
    {
      ContentTypes = reader.Many(nameOf("contentType"), (_, value) => value),
      AuthorNames = reader.Many(nameOf("authorName"), (_, value) => value, MaxAuthorNameLength),
      UploadedBy = reader.Many(nameOf("uploadedBy"), (_, value) => value),
      DocumentTypeIds = typeIds,
      Untyped = untyped,
      TagIds = tagIds,
      Untagged = untagged,
      StatusIds = statusIds,
      StatusCategories = reader.Many(nameOf("statusCategory"), (name, value) => ParseCategory(reader, name, value)),
      NoStatus = noStatus,
      AssignedToIds = assigneeIds,
      Unassigned = unassigned,
    };
  }

  // "documentType" -> "excludeDocumentType".
  private static string ExcludeName(string name) => "exclude" + char.ToUpperInvariant(name[0]) + name[1..];

  private static TagMatchMode ParseTagMode(Reader reader)
  {
    string mode = reader.Single("tagMode") ?? "any";
    if (string.Equals(mode, "all", StringComparison.OrdinalIgnoreCase))
    {
      return TagMatchMode.All;
    }

    if (!string.Equals(mode, "any", StringComparison.OrdinalIgnoreCase))
    {
      reader.Fail(TagModeError);
    }

    return TagMatchMode.Any;
  }

  // A repeatable parameter of ids, one of which may be "none".
  private static (IReadOnlyList<Guid> Ids, bool None) ParseIdsOrNone(Reader reader, string name)
  {
    List<string> values = reader.Many(name, (_, value) => value);
    return (
      values.Where(v => !IsNone(v)).Select(v => ParseId(reader, name, v)).ToList(),
      values.Any(IsNone));
  }

  private static bool IsNone(string value) => string.Equals(value.Trim(), None, StringComparison.OrdinalIgnoreCase);

  private static StatusCategory ParseCategory(Reader reader, string name, string value)
  {
    if (StatusRules.TryParseCategory(value, out StatusCategory category))
    {
      return category;
    }

    reader.Fail(name == "statusCategory" ? StatusCategoryError : ExcludeStatusCategoryError);
    return default;
  }

  // <name>=<choice>, or a range <name>From and <name>To; not both.
  private static DayFilter ParseDays(Reader reader, string name, IReadOnlyList<DayChoice> choices)
  {
    DateOnly? from = reader.Date(name + "From");
    DateOnly? to = reader.Date(name + "To");
    reader.CheckOrder(name + "From", from, name + "To", to);
    if (reader.Single(name) is not string text)
    {
      return from is null && to is null ? DayFilter.Any : new DayFilter(null, from, to);
    }

    DayChoice? choice = DayChoices.Parse(choices, text);
    if (choice is null)
    {
      reader.Fail($"{name} must be one of {string.Join(", ", choices.Select(DayChoices.NameOf))}.");
    }
    else if (from is not null || to is not null)
    {
      reader.Fail($"{name} can't be combined with {name}From or {name}To.");
    }

    return new DayFilter(choice);
  }

  // routedToMe=true|false (case ignored); anything else fails the request.
  private static bool ParseRoutedToMe(Reader reader)
  {
    string? value = reader.Single("routedToMe");
    if (value is null)
    {
      return false;
    }

    if (bool.TryParse(value, out bool routed))
    {
      return routed;
    }

    reader.Fail(RoutedToMeError);
    return false;
  }

  private static Guid ParseId(Reader reader, string name, string value)
  {
    if (Guid.TryParse(value, out Guid id))
    {
      return id;
    }

    reader.Fail($"{name} values must be ids or '{None}'.");
    return Guid.Empty;
  }

  private static long ParseDocumentNumber(Reader reader, string name, string value)
  {
    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number) && number >= 1)
    {
      return number;
    }

    reader.Fail($"{name} must be a whole number from 1 to {long.MaxValue}.");
    return 0;
  }

  private static MetadataEntry ParsePair(Reader reader, string name, string value)
  {
    if (MetadataPairs.TryParse(value, out string? key, out string? pairValue))
    {
      return new MetadataEntry(key, pairValue);
    }

    reader.Fail($"{name} values must be key=value with a lowercase key of letters, digits, '_', '.' or '-'.");
    return new MetadataEntry(string.Empty, string.Empty);
  }

  /// <summary>Reads parameters and keeps the first problem found.</summary>
  private sealed class Reader(IReadOnlyDictionary<string, StringValues> query)
  {
    public string? Error { get; private set; }

    public void Fail(string message) => Error ??= message;

    // A parameter given at most once; blank counts as not given.
    public string? Single(string name)
    {
      List<string> values = NonBlank(name);
      if (values.Count > 1)
      {
        Fail($"{name} can be given only once.");
      }

      return values.Count == 0 ? null : values[0];
    }

    // Digits only (no sign, spaces or decimals), so "-1", "1.5" and "abc" are all rejected.
    public int Int(string name, int defaultValue, int min, int max)
    {
      string? text = Single(name);
      if (text is null)
      {
        return defaultValue;
      }

      if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= min && value <= max)
      {
        return value;
      }

      Fail($"{name} must be a whole number from {min} to {max}.");
      return defaultValue;
    }

    public string? Words(string name)
    {
      string? text = Single(name);
      if (text is not null && text.Length > MaxValueLength)
      {
        Fail($"{name} cannot be longer than {MaxValueLength} characters.");
      }

      return text;
    }

    public DateOnly? Date(string name)
    {
      string? text = Single(name);
      if (text is null)
      {
        return null;
      }

      if (DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
      {
        return date;
      }

      Fail($"{name} must be a date written yyyy-MM-dd.");
      return null;
    }

    public List<T> Many<T>(string name, Func<string, string, T> parse, int maxLength = MaxValueLength)
    {
      List<string> values = NonBlank(name);
      if (values.Count > MaxValuesPerParameter)
      {
        Fail($"{name} can be given at most {MaxValuesPerParameter} times.");
        return [];
      }

      if (values.Any(v => v.Length > maxLength))
      {
        Fail($"Each {name} value can be at most {maxLength} characters long.");
        return [];
      }

      return values.Select(v => parse(name, v)).ToList();
    }

    public void CheckOrder(string fromName, DateOnly? from, string toName, DateOnly? to)
    {
      if (from is DateOnly fromDay && to is DateOnly toDay && fromDay > toDay)
      {
        Fail($"{fromName} cannot be after {toName}.");
      }
    }

    private List<string> NonBlank(string name) =>
      query.TryGetValue(name, out StringValues values)
        ? values.OfType<string>().Where(v => !string.IsNullOrWhiteSpace(v)).ToList()
        : [];
  }
}