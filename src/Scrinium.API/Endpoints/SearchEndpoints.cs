using System.Globalization;
using Microsoft.Extensions.Primitives;
using Scrinium.API.Metadata;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/search</c>: a page of the bundles the caller may see that match the words and
/// filters, one hit per bundle; and <c>GET /api/search/facets</c> (POC-6): how many documents each filter option
/// would match. The parameters are read by <see cref="SearchRequestParser"/>.
/// </summary>
public static class SearchEndpoints
{
  /// <summary>The page size when <c>limit</c> is not given.</summary>
  public const int DefaultLimit = SearchRequestParser.DefaultLimit;

  /// <summary>The largest allowed <c>limit</c>.</summary>
  public const int MaxLimit = SearchRequestParser.MaxLimit;

  /// <summary>The largest allowed <c>offset</c>.</summary>
  public const int MaxOffset = SearchRequestParser.MaxOffset;

  /// <summary>The longest allowed <c>q</c>, in characters.</summary>
  public const int MaxQueryLength = SearchRequestParser.MaxQueryLength;

  /// <summary>The most words allowed in <c>q</c>.</summary>
  public const int MaxQueryWords = SearchRequestParser.MaxQueryWords;

  /// <summary>The endpoint's OpenAPI description: what <c>q</c> understands.</summary>
  public const string Description = """
    Searches the bundles the caller may see; one hit per bundle, its best-matching page. `q` is the
    search box text, matched against the title, page text, file names and file metadata of the whole bundle:

    - `invoice receipt`: both words, on the same page or on different ones (each word may match in any of
      those fields). A bundle with all words on one page ranks higher
    - `invoice OR receipt`: either word (only uppercase `OR`, `AND` and `NOT` are operators)
    - `-draft` or `NOT draft`: leave out documents with the word on any page
    - `"due date"`: the exact phrase, on one page
    - `inv*`: words starting with `inv` (prefixes aren't stemmed)
    - `acme (invoice OR receipt)`: use parentheses to group. Without them the text is read left to
      right: `acme invoice OR receipt` means `(acme invoice) OR receipt`.
    - a single whole number also finds the bundle with that document number

    Page text is matched in English: `invoices` finds `invoice`. Common English words such as `the`,
    `a` and lowercase `or`, `and`, `not` are ignored, so they neither narrow a search nor find anything
    on their own. Field syntax (`author:doe`) isn't supported; use the filter parameters. Broken syntax
    (an unclosed quote or parenthesis, an operator with nothing on one side) is read as plain words.
    At most 500 characters and 64 words. `total` is exact.

    `sort` orders the bundles: `relevance` (the default; best match first, or newest uploaded first
    when `q` is blank), `uploaded_desc`, `uploaded_asc`, `doc_number_asc`, `doc_number_desc`,
    `title_asc`, `title_desc`, `author_asc`, `author_desc`, `pages_asc`, `pages_desc`, `file_type_asc`
    or `file_type_desc`. Titles and authors sort ignoring case and accents; an untitled document sorts
    by its file's title or name. Documents without an author or a known file type come last either way.
    A document of several files sorts by its first file's title, author and type (the first that has one), and by
    its newest upload (`uploaded_desc`) or oldest (`uploaded_asc`). The filters match the document, so two
    filters may be met by two of its files.

    `pages` (0 to 1000, default 20) is how many of each bundle's matching pages, those with any of the
    words, a hit lists in `matchingPages`, in page order; `matchingPageCount` counts them all, even above
    that. With a `q` that is blank or only leaves words out every page matches, so only the count is
    returned; `pages=0` returns neither. A bundle found only by its title, its files or a filter shows its
    first page, without a snippet or matching pages. `tookMs` is the search's own time.

    `scope=page` wants all words on one page instead, and lists only such pages (finding inside a document);
    `scope=document` is the default.

    `routedToMe=true` keeps only documents carrying an Access tag (active or archived) that one of the
    caller's groups may remove; with no such tag the result is empty.

    `tz` is the caller's IANA time zone (e.g. `Europe/Berlin`; UTC when left out). The day filters
    (`uploadedFrom`, `uploadedTo`, `createdFrom`, `createdTo`) and the facets' uploads histogram use
    its days. A Windows time zone id with an IANA equivalent is accepted too.
    """;

  /// <summary>The facets endpoint's OpenAPI description.</summary>
  public const string FacetsDescription = """
    Counts, for the same `q`, filters, `routedToMe` and `tz` as `GET /api/search`, how many documents each
    filter option would match: document types (with "No type", `id` null), file types and their groups, tags,
    uploaders, authors, "Routed to me" and uploads per day, week or month. Each facet is counted with every filter except its
    own, so picking an option keeps the other options' counts in that facet.

    `fileTypeGroups` counts `pdf`, `word`, `excel`, `powerpoint` and `images`, each document once per group.
    `authors` lists exact names, as `authorName` takes them; `author` matches words of a name instead.

    `tagLimit`, `uploaderLimit` and `authorLimit` (1 to 200, default 10) are how many of the most used tags
    and most frequent uploaders and authors are listed; selected values beyond them, and the caller under `uploadedBy`, are
    listed too. Every count is an exact number of documents. A document of several files or uploads counts
    under each of them. The histogram spans `uploadedFrom` to `uploadedTo`, or the last 30 days: a bar per day up to
    62 days, per week (Monday to Sunday) up to 366, otherwise per month, in `tz`'s days. `offset`, `limit`,
    `sort`, `pages` and `scope` are accepted and ignored.
    """;

  /// <summary>The name shown for an uploader id with no principal.</summary>
  public const string UnknownUploader = "Unknown user";

  /// <summary>Maps the search and facets endpoints.</summary>
  public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/search", SearchAsync)
      .WithDescription(Description)
      .AddEndpointFilter(new SearchActivityFilter(SearchCallKind.Search))
      .RequireAuthorization();
    app.MapGet("/api/search/facets", GetFacetsAsync)
      .WithDescription(FacetsDescription)
      .AddEndpointFilter(new SearchActivityFilter(SearchCallKind.Facets))
      .RequireAuthorization();
  }

  private static async Task<IResult> SearchAsync(HttpContext context, ICurrentPrincipal caller, ISearchService searchService, IBundleReader bundleReader, ListNameCache listNames, ITagRepository tags, IDocumentTypeRepository documentTypes, IAccessTagRepository accessTags)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    Dictionary<string, StringValues> query = context.Request.Query.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    if (!SearchRequestParser.TryParse(query, out SheetSearchRequest? request, out string? errorMessage))
    {
      return Results.BadRequest(errorMessage);
    }

    if (request.Filters.RoutedToMe)
    {
      // "Routed to me" (POC-5b): the Access tags the caller's groups may remove; none is an empty result, not an error.
      IReadOnlyList<Identity> routed = await accessTags.ListRemovableByAsync(tokens, context.RequestAborted);
      if (routed.Count == 0)
      {
        return Results.Ok(new SearchResponse(0, request.Offset, request.Limit, [], 0));
      }

      request = request with { Filters = request.Filters with { RoutedTagIds = routed.Select(id => id.Value).ToList() } };
    }

    SheetSearchResult result = await searchService.SearchSheetsAsync(request, tokens, context.RequestAborted);

    // Positions are sparse and only the database knows the current order, so the page numbers of every
    // hit and matching sheet come from one query; sheets that moved since they were indexed drop out.
    List<SheetDocumentKey> found = result.Hits
      .SelectMany(h => (h.MatchingSheets ?? []).Select(m => m.SheetId).Prepend(h.SheetId).Select(id => new SheetDocumentKey(h.BundleId, id)))
      .Distinct()
      .ToList();
    IReadOnlyDictionary<Identity, int> pageNumbers = await bundleReader.GetPageNumbersAsync(found, tokens, context.RequestAborted);
    ListNames names = result.Hits.Count == 0 ? ListNames.Empty : await listNames.GetAsync(tags, documentTypes, context.RequestAborted);
    List<SearchHitResponse> hits = result.Hits.Select(h => ToHitResponse(h, pageNumbers, names)).ToList();
    return Results.Ok(new SearchResponse(
      result.Total,
      request.Offset,
      request.Limit,
      hits,
      result.TookMs));
  }

  private static async Task<IResult> GetFacetsAsync(HttpContext context, ICurrentPrincipal caller, ISearchService searchService, IAccessTagRepository accessTags, IPrincipalRepository principals, TimeProvider timeProvider)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    Dictionary<string, StringValues> query = context.Request.Query.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    if (!SearchRequestParser.TryParse(query, out SheetSearchRequest? request, out string? errorMessage)
      || !SearchRequestParser.TryParseFacetLimits(query, out int tagLimit, out int uploaderLimit, out int authorLimit, out errorMessage))
    {
      return Results.BadRequest(errorMessage);
    }

    // The parser accepted the zone, so it is known here.
    TimeZoneInfo zone = TimeZoneParameter.ZoneOf(request.TimeZoneId) ?? TimeZoneInfo.Utc;
    DateOnly today = TodayIn(timeProvider.GetUtcNow(), zone);
    UploadHistogramSpan span = UploadHistogramSpan.For(request.Filters.UploadedFrom, request.Filters.UploadedTo, today);
    string callerId = caller.PrincipalId.Value.ToString("D");

    // "Routed to me" (POC-5b): always counted when the caller has routed tags; a filter only when it is on.
    IReadOnlyList<Identity> routed = await accessTags.ListRemovableByAsync(tokens, context.RequestAborted);
    List<Guid> routedIds = routed.Select(id => id.Value).ToList();
    SheetSearchFilters filters = request.Filters;
    if (filters.RoutedToMe)
    {
      if (routedIds.Count == 0)
      {
        // As search answers empty: nothing can match, so every count is 0.
        SheetFacetResult empty = SheetFacetResult.Empty(span.Interval) with
        {
          Uploaded = new UploadHistogram(span.Interval, EmptyBuckets(span)),
        };
        IReadOnlyList<Principal> self = await principals.GetByIdsAsync([caller.PrincipalId], context.RequestAborted);
        return Results.Ok(ToFacetsResponse(empty, self.ToDictionary(p => p.Id.Value), callerId, request.TimeZoneId));
      }

      filters = filters with { RoutedTagIds = routedIds };
    }

    SheetFacetRequest facetRequest = new(request.Query, filters, request.TimeZoneId, span, tagLimit, uploaderLimit, callerId)
    {
      RoutedCountTagIds = routedIds,
      AuthorLimit = authorLimit,
    };
    SheetFacetResult result = await searchService.GetFacetsAsync(facetRequest, tokens, context.RequestAborted);

    // Only ids in the buckets (and the caller, always listed) are resolved, so no other name leaves the server.
    List<Identity> uploaderIds = result.Uploaders
      .Select(u => Guid.TryParse(u.Value, out Guid id) ? id : Guid.Empty)
      .Append(caller.PrincipalId.Value)
      .Where(id => id != Guid.Empty)
      .Distinct()
      .Select(id => new Identity(id))
      .ToList();
    IReadOnlyList<Principal> found = await principals.GetByIdsAsync(uploaderIds, context.RequestAborted);
    return Results.Ok(ToFacetsResponse(result, found.ToDictionary(p => p.Id.Value), callerId, request.TimeZoneId));
  }

  // Every period of the span with a count of 0, for the empty "Routed to me" answer.
  private static List<HistogramBucket> EmptyBuckets(UploadHistogramSpan span)
  {
    List<HistogramBucket> buckets = [];
    for (DateOnly start = span.From; start <= span.To;)
    {
      buckets.Add(new HistogramBucket(start, 0));
      start = span.Interval switch
      {
        HistogramInterval.Day => start.AddDays(1),
        HistogramInterval.Week => start.AddDays(7),
        _ => start.AddMonths(1),
      };
    }

    return buckets;
  }

  /// <summary>
  /// The facets answer as the API returns it: uploader names from <paramref name="principals"/> ("Unknown user" when
  /// missing), the caller marked <c>isMe</c> and added with 0 when absent, "No type" last.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SearchFacetsResponse ToFacetsResponse(SheetFacetResult result, IReadOnlyDictionary<Guid, Principal> principals, string callerId, string timeZoneId)
  {
    ArgumentNullException.ThrowIfNull(result);
    ArgumentNullException.ThrowIfNull(principals);
    ArgumentException.ThrowIfNullOrWhiteSpace(callerId);
    ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);

    List<FacetDocumentTypeResponse> types = result.DocumentTypes
      .Where(c => c.Value is not null)
      .Select(c => Guid.TryParse(c.Value, out Guid id) ? new FacetDocumentTypeResponse(id, c.Count) : null)
      .OfType<FacetDocumentTypeResponse>()
      .Concat(result.DocumentTypes.Where(c => c.Value is null).Select(c => new FacetDocumentTypeResponse(null, c.Count)))
      .ToList();
    List<FacetTagResponse> tags = result.Tags
      .Select(c => Guid.TryParse(c.Value, out Guid id) ? new FacetTagResponse(id, c.Count) : null)
      .OfType<FacetTagResponse>()
      .ToList();
    List<FacetUploaderResponse> uploaders = [];
    foreach (FacetCount count in result.Uploaders)
    {
      if (count.Value is string id)
      {
        uploaders.Add(new FacetUploaderResponse(id, NameOf(principals, id), string.Equals(id, callerId, StringComparison.OrdinalIgnoreCase), count.Count));
      }
    }

    if (!uploaders.Any(u => u.IsMe))
    {
      uploaders.Add(new FacetUploaderResponse(callerId, NameOf(principals, callerId), true, 0));
    }

    return new SearchFacetsResponse(
      types,
      result.FileTypes.Where(c => c.Value is not null).Select(c => new FacetFileTypeResponse(c.Value ?? string.Empty, c.Count)).ToList(),
      tags,
      uploaders,
      result.RoutedToMe,
      new UploadHistogramResponse(
        result.Uploaded.Interval switch
        {
          HistogramInterval.Day => "day",
          HistogramInterval.Week => "week",
          _ => "month",
        },
        timeZoneId,
        result.Uploaded.Buckets.Select(b => new HistogramBucketResponse(b.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), b.Count)).ToList()),
      result.TookMs,
      result.FileTypeGroups.Where(c => c.Value is not null).Select(c => new FacetFileTypeGroupResponse(c.Value ?? string.Empty, c.Count)).ToList(),
      result.Authors.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => new FacetAuthorResponse(c.Value ?? string.Empty, c.Count)).ToList());
  }

  /// <summary>The day it is in <paramref name="zone"/> at <paramref name="now"/>: the caller's "today" for the histogram.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  public static DateOnly TodayIn(DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
  }

  private static string NameOf(IReadOnlyDictionary<Guid, Principal> principals, string principalId) =>
    Guid.TryParse(principalId, out Guid id) && principals.TryGetValue(id, out Principal? principal) ? principal.DisplayName : UnknownUploader;

  /// <summary>
  /// The matching pages of a hit in page order, without the sheets <paramref name="pageNumbers"/> lacks;
  /// <c>null</c> when the hit lists no sheets.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<MatchingPageResponse>? ToMatchingPages(SheetSearchHit hit, IReadOnlyDictionary<Identity, int> pageNumbers)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(pageNumbers);

    return hit.MatchingSheets?
      .Where(m => pageNumbers.ContainsKey(m.SheetId))
      .Select(m => new MatchingPageResponse(m.SheetId.Value, pageNumbers[m.SheetId]))
      .OrderBy(p => p.PageNumber)
      .ToList();
  }

  /// <summary>
  /// A hit as the API returns it, with its page number from <paramref name="pageNumbers"/> (<c>null</c> when missing)
  /// and its type's and tags' names from <paramref name="names"/> (an id with no name, e.g. a deleted entry, is left out).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SearchHitResponse ToHitResponse(SheetSearchHit hit, IReadOnlyDictionary<Identity, int> pageNumbers, ListNames names)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(pageNumbers);
    ArgumentNullException.ThrowIfNull(names);
    SearchHitDocumentTypeResponse? type = hit.DocumentTypeId is { } typeId && names.DocumentTypes.TryGetValue(typeId, out DocumentType? found)
      ? new SearchHitDocumentTypeResponse(found.Id.Value, found.Name)
      : null;
    List<SearchHitTagResponse> tags = (hit.TagIds ?? [])
      .Select(id => names.Tags.GetValueOrDefault(id))
      .OfType<Tag>()
      .OrderBy(t => t.NameKey, StringComparer.Ordinal)
      .Select(t => new SearchHitTagResponse(t.Id.Value, t.Name, TagRules.ColorName(t.Color), TagRules.KindName(t.Kind)))
      .ToList();
    return new(
      hit.SheetId.Value,
      hit.BundleId.Value,
      pageNumbers.TryGetValue(hit.SheetId, out int pageNumber) ? pageNumber : null,
      hit.DocumentNumber,
      hit.FileName,
      hit.ContentType,
      hit.UploadedAt,
      hit.Snippet?.Select(p => new SnippetPartResponse(p.Text, p.Match)).ToList(),
      hit.FileTitle,
      hit.FileAuthor,
      ToMatchingPages(hit, pageNumbers),
      hit.MatchingSheetCount,
      hit.Title,
      type,
      tags,
      hit.PageCount);
  }
}