using System.Globalization;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>Maps <c>GET /api/search</c>: a page of the sheets the caller may see whose bundle name matches.</summary>
public static class SearchEndpoints
{
  /// <summary>The page size when <c>limit</c> is not given.</summary>
  public const int DefaultLimit = 20;

  /// <summary>The largest allowed <c>limit</c>.</summary>
  public const int MaxLimit = 100;

  /// <summary>The largest allowed <c>offset</c>; Solr gets slower the deeper a page is.</summary>
  public const int MaxOffset = 10_000;

  /// <summary>The longest allowed <c>q</c>, in characters.</summary>
  public const int MaxQueryLength = 500;

  /// <summary>Maps the search endpoint.</summary>
  public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/search", SearchAsync)
      .RequireAuthorization();
  }

  private static async Task<IResult> SearchAsync(HttpContext context, ISearchService searchService, string? q, string? offset, string? limit)
  {
    IReadOnlyList<string> tokens = AccessTokens.FromClaims(context.User);
    if (tokens.Count == 0)
    {
      return Results.Problem("An authenticated user with at least one access token is required.", statusCode: StatusCodes.Status403Forbidden);
    }

    string query = q ?? string.Empty;
    if (query.Length > MaxQueryLength)
    {
      return Results.BadRequest($"q cannot be longer than {MaxQueryLength} characters.");
    }

    if (!TryParseInRange(offset, 0, 0, MaxOffset, out int offsetValue))
    {
      return Results.BadRequest($"offset must be a whole number from 0 to {MaxOffset}.");
    }

    if (!TryParseInRange(limit, DefaultLimit, 1, MaxLimit, out int limitValue))
    {
      return Results.BadRequest($"limit must be a whole number from 1 to {MaxLimit}.");
    }

    SheetSearchResult result = await searchService.SearchSheetsAsync(query, tokens, offsetValue, limitValue, context.RequestAborted);

    List<SearchHitResponse> hits = result.Hits
      .Select(h => new SearchHitResponse(h.SheetId.Value, h.RootId.Value, h.SequenceNumber, h.DocumentNumber))
      .ToList();
    return Results.Ok(new SearchResponse(result.Total, offsetValue, limitValue, hits));
  }

  // Digits only (no sign, spaces or decimals), so "-1", "1.5" and "abc" are all rejected.
  private static bool TryParseInRange(string? text, int defaultValue, int min, int max, out int value)
  {
    if (string.IsNullOrEmpty(text))
    {
      value = defaultValue;
      return true;
    }

    return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
  }
}