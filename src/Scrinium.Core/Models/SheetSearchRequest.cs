namespace Scrinium.Core.Models;

/// <summary>One search: the user's words, the page of bundles wanted and the structured filters.</summary>
/// <param name="Query">The user's words; all must match, on any pages of a bundle (see <see cref="WithinOnePage"/>), a quoted phrase on one page. Blank matches every visible bundle.</param>
/// <param name="Offset">How many bundles to skip (0 or more).</param>
/// <param name="Limit">The most bundles to return (1 or more).</param>
/// <param name="Filters">The structured filters.</param>
/// <param name="Sort">The order of the bundles.</param>
/// <param name="MatchingPages">
/// How many matching sheets to return per bundle (<see cref="SheetSearchHit.MatchingSheets"/>), lowest
/// position first; 0 returns neither the sheets nor their count.
/// </param>
public sealed record SheetSearchRequest(string Query, int Offset, int Limit, SheetSearchFilters Filters, SearchSort Sort = SearchSort.Relevance, int MatchingPages = 0)
{
  /// <summary>The IANA time zone the day filters use (SEARCH-6), e.g. <c>Europe/Berlin</c>; <c>UTC</c> by default.</summary>
  public string TimeZoneId { get; init; } = "UTC";

  /// <summary>The caller's day and the statuses' categories (WORK-1); needed by the status category and named date filters.</summary>
  public SearchWorkContext? Work { get; init; }

  /// <summary>
  /// <c>true</c> when one page must have all the words: finding inside an open document. Matching pages are then the pages with
  /// all of them, not those with any.
  /// </summary>
  public bool WithinOnePage { get; init; }
}