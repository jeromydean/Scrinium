using Microsoft.Extensions.Primitives;
using Scrinium.API.Metadata;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/search</c>: a page of the bundles the caller may see that match the words and
/// filters, one hit per bundle. The parameters are read by <see cref="SearchRequestParser"/>.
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
    search box text, matched against the page text, file name and file metadata:

    - `invoice receipt`: both words (each word may match in any of those fields)
    - `invoice OR receipt`: either word (only uppercase `OR`, `AND` and `NOT` are operators)
    - `-draft` or `NOT draft`: leave out documents containing the word
    - `"due date"`: the exact phrase
    - `inv*`: words starting with `inv` (prefixes aren't stemmed)
    - `acme (invoice OR receipt)`: use parentheses to group. Without them the text is read left to
      right: `acme invoice OR receipt` means `(acme invoice) OR receipt`.
    - a single whole number also finds the bundle with that document number

    Page text is matched in English: `invoices` finds `invoice`. Common English words such as `the`,
    `a` and lowercase `or`, `and`, `not` are ignored, so they neither narrow a search nor find anything
    on their own. Field syntax (`author:doe`) isn't supported; use the filter parameters. Broken syntax
    (an unclosed quote or parenthesis, an operator with nothing on one side) is read as plain words.
    At most 500 characters and 64 words. `total` is exact up to about 40,000 bundles and an estimate
    (within about 1%) above that.

    `sort` orders the bundles: `relevance` (the default; best match first, or newest uploaded first
    when `q` is blank), `uploaded_desc`, `uploaded_asc` or `doc_number` (lowest first).

    `pages` (0 to 1000, default 20) is how many of each bundle's matching pages a hit lists in
    `matchingPages`, in page order; `matchingPageCount` counts them all, even above that. With a blank
    `q` every page matches, so only the count is returned; `pages=0` returns neither.
    `matchingPageTotal` is the number of matching pages (not bundles) across all hits;
    `matchingPageTotalIsLowerBound` says counting stopped there. `tookMs` is the search's own time.

    `routedToMe=true` keeps only documents carrying an Access tag (active or archived) that one of the
    caller's groups may remove; with no such tag the result is empty.
    """;

  /// <summary>Maps the search endpoint.</summary>
  public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/search", SearchAsync)
      .WithDescription(Description)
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
        return Results.Ok(new SearchResponse(0, request.Offset, request.Limit, [], 0, false, 0));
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
      result.MatchingSheetTotal,
      result.MatchingSheetTotalIsLowerBound,
      result.TookMs));
  }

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
      tags);
  }
}