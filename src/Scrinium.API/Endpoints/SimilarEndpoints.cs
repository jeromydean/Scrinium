using System.Globalization;
using Scrinium.API.Metadata;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/bundles/{bundleId}/similar</c> (SEARCH-19): the documents whose page text is most like the
/// bundle's, among those the caller may see. The caller must be able to see the bundle itself, otherwise 404.
/// </summary>
public static class SimilarEndpoints
{
  /// <summary>How many documents are returned when <c>limit</c> is not given.</summary>
  public const int DefaultLimit = 10;

  /// <summary>The largest allowed <c>limit</c>.</summary>
  public const int MaxLimit = 50;

  /// <summary>How many of the bundle's first pages are compared; the rest of a long document adds little but cost.</summary>
  public const int MaxComparedPages = 20;

  /// <summary>The 400 detail for a bad <c>limit</c>.</summary>
  public static readonly string LimitDetail = string.Format(CultureInfo.InvariantCulture, "limit must be a whole number from 1 to {0}.", MaxLimit);

  /// <summary>The endpoint's OpenAPI description.</summary>
  public const string Description = """
    The documents most like this one by their page text, best first, among the documents the caller
    may see; never the document itself. One hit per document, its most similar page. Only the first
    20 pages of this document are compared. `limit` is 1 to 50 (default 10). Hits carry no snippet
    and no matching pages. A document without page text has no similar documents.
    """;

  /// <summary>Maps the endpoint.</summary>
  public static void MapSimilarEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/bundles/{bundleId:guid}/similar", GetSimilarAsync)
      .WithDescription(Description)
      .AddEndpointFilter(new SearchActivityFilter(SearchCallKind.Similar))
      .RequireAuthorization();
  }

  /// <summary>Reads <c>limit</c>: <see cref="DefaultLimit"/> when missing; <c>null</c> when it isn't 1 to <see cref="MaxLimit"/>.</summary>
  public static int? ParseLimit(string? value)
  {
    if (string.IsNullOrEmpty(value))
    {
      return DefaultLimit;
    }

    return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int limit) && limit is >= 1 and <= MaxLimit
      ? limit
      : null;
  }

  private static async Task<IResult> GetSimilarAsync(HttpContext context, ICurrentPrincipal caller, IBundleReader reader, ISearchService searchService, ListNameCache listNames, ITagRepository tags, IDocumentTypeRepository documentTypes, IStatusRepository statuses, IPrincipalRepository principals, Guid bundleId)
  {
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    if (ParseLimit(context.Request.Query["limit"].ToString()) is not int limit)
    {
      return Results.BadRequest(LimitDetail);
    }

    if (await reader.GetSheetsAsync(Identity.FromGuid(bundleId), tokens, context.RequestAborted) is not BundleSheetsResult.Found found)
    {
      return Results.Problem(BundleEndpoints.BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    List<Identity> compared = found.Bundle.Sheets.Take(MaxComparedPages).Select(s => s.Id).ToList();
    if (compared.Count == 0)
    {
      return Results.Ok(new SimilarResponse(bundleId, []));
    }

    SheetSearchResult result = await searchService.FindSimilarAsync(new SimilarSearchRequest(found.Bundle.BundleId, compared, limit), tokens, context.RequestAborted);
    List<SheetDocumentKey> keys = result.Hits.Select(h => new SheetDocumentKey(h.BundleId, h.SheetId)).Distinct().ToList();
    IReadOnlyDictionary<Identity, int> pageNumbers = await reader.GetPageNumbersAsync(keys, tokens, context.RequestAborted);
    ListNames names = result.Hits.Count == 0 ? ListNames.Empty : await listNames.GetAsync(tags, documentTypes, statuses, context.RequestAborted);
    IReadOnlyDictionary<Identity, Principal> assignees = await SearchEndpoints.AssigneesOfAsync(result.Hits, principals, context.RequestAborted);
    List<SearchHitResponse> hits = result.Hits.Select(h => SearchEndpoints.ToHitResponse(h, pageNumbers, names, assignees)).ToList();
    return Results.Ok(new SimilarResponse(bundleId, hits));
  }
}