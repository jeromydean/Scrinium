using Microsoft.Extensions.Primitives;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;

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

  /// <summary>Maps the search endpoint.</summary>
  public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/search", SearchAsync)
      .RequireAuthorization();
  }

  private static async Task<IResult> SearchAsync(HttpContext context, ISearchService searchService)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem("An authenticated user with at least one access token is required.", statusCode: StatusCodes.Status403Forbidden);
    }

    Dictionary<string, StringValues> query = context.Request.Query.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    if (!SearchRequestParser.TryParse(query, out SheetSearchRequest? request, out string? errorMessage))
    {
      return Results.BadRequest(errorMessage);
    }

    SheetSearchResult result = await searchService.SearchSheetsAsync(request, tokens, context.RequestAborted);

    List<SearchHitResponse> hits = result.Hits.Select(ToResponse).ToList();
    return Results.Ok(new SearchResponse(result.Total, request.Offset, request.Limit, hits));
  }

  private static SearchHitResponse ToResponse(SheetSearchHit hit) =>
    new(
      hit.SheetId.Value,
      hit.RootId.Value,
      hit.SequenceNumber,
      hit.DocumentNumber,
      hit.FileName,
      hit.ContentType,
      hit.UploadedAt,
      hit.Snippet?.Select(p => new SnippetPartResponse(p.Text, p.Match)).ToList());
}