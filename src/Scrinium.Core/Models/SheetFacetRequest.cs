namespace Scrinium.Core.Models;

/// <summary>
/// One facets request (POC-6, SEARCH-4): the same words and filters as a search, plus what the counts need. Each
/// facet counts with every filter except its own.
/// </summary>
/// <param name="Query">The user's words; blank matches every visible bundle.</param>
/// <param name="Filters">The search's filters. <see cref="SheetSearchFilters.RoutedTagIds"/> is the "Routed to me" filter, set only when it is on.</param>
/// <param name="TimeZoneId">The IANA time zone the day filters and the histogram use, e.g. <c>Europe/Berlin</c> or <c>UTC</c>.</param>
/// <param name="Histogram">The span and interval of the uploads histogram.</param>
/// <param name="TagLimit">How many of the most used tags to count (1 or more).</param>
/// <param name="UploaderLimit">How many of the most frequent uploaders to count (1 or more).</param>
/// <param name="CallerPrincipalId">The caller's principal id, always counted under Uploaded by, or <c>null</c>.</param>
public sealed record SheetFacetRequest(
  string Query,
  SheetSearchFilters Filters,
  string TimeZoneId,
  UploadHistogramSpan Histogram,
  int TagLimit,
  int UploaderLimit,
  string? CallerPrincipalId)
{
  /// <summary>How many of the most frequent authors to count (1 or more, UI-46).</summary>
  public int AuthorLimit { get; init; } = 10;

  /// <summary>
  /// The caller's "Routed to me" tags, counted as the Routed to me option; empty when the caller has none, and then
  /// there is no Routed to me count.
  /// </summary>
  public IReadOnlyList<Guid> RoutedCountTagIds { get; init; } = [];

  /// <summary>How many of the most frequent assignees to count (1 or more, WORK-1).</summary>
  public int AssigneeLimit { get; init; } = 10;

  /// <summary>The caller's groups, counted under Assigned to when documents are assigned to them (WORK-1).</summary>
  public IReadOnlyList<Guid> CallerGroupIds { get; init; } = [];

  /// <summary>The caller's day and the statuses' categories (WORK-1); without it no date choice is counted.</summary>
  public SearchWorkContext? Work { get; init; }
}