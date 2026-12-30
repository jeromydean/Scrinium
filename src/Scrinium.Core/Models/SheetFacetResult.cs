namespace Scrinium.Core.Models;

/// <summary>
/// The counts of a facets request (POC-6, SEARCH-4). Every count is the number of distinct bundles: exact up to
/// 3,000 per option, within about 1% above.
/// </summary>
/// <param name="DocumentTypes">Every document type with matches, and "No type" (<see cref="FacetCount.Value"/> <c>null</c>).</param>
/// <param name="FileTypes">Every content type with matches.</param>
/// <param name="Tags">The most used tags (up to the request's limit), then the selected tags beyond them.</param>
/// <param name="Uploaders">The most frequent uploaders (up to the limit), then the selected ones and the caller beyond them.</param>
/// <param name="RoutedToMe">The "Routed to me" count, or <c>null</c> when the caller has no routed tags.</param>
/// <param name="Uploaded">The uploads histogram.</param>
public sealed record SheetFacetResult(
  IReadOnlyList<FacetCount> DocumentTypes,
  IReadOnlyList<FacetCount> FileTypes,
  IReadOnlyList<FacetCount> Tags,
  IReadOnlyList<FacetCount> Uploaders,
  long? RoutedToMe,
  UploadHistogram Uploaded)
{
  /// <summary>
  /// Every group of <see cref="Ingestion.ContentTypes.Groups"/> by key (UI-46). A bundle with two types of one group counts once,
  /// so a group's count can be lower than its types' counts together.
  /// </summary>
  public IReadOnlyList<FacetCount> FileTypeGroups { get; init; } = [];

  /// <summary>The most frequent authors by exact name (up to the limit), then the selected names beyond them (UI-46).</summary>
  public IReadOnlyList<FacetCount> Authors { get; init; } = [];

  /// <summary>Every status with matches, and "No status" (<see cref="FacetCount.Value"/> <c>null</c>) (WORK-1).</summary>
  public IReadOnlyList<FacetCount> Statuses { get; init; } = [];

  /// <summary>
  /// The most frequent assignees, then the selected ones, the caller and the caller's groups beyond them, and "Unassigned"
  /// (<see cref="FacetCount.Value"/> <c>null</c>) last (WORK-1).
  /// </summary>
  public IReadOnlyList<FacetCount> Assignees { get; init; } = [];

  /// <summary>Every named document date choice (<see cref="Search.DayChoices.NameOf"/>) (WORK-1).</summary>
  public IReadOnlyList<FacetCount> DocumentDates { get; init; } = [];

  /// <summary>Every named due date choice (WORK-1).</summary>
  public IReadOnlyList<FacetCount> DueDates { get; init; } = [];

  /// <summary>Every named expiry date choice (WORK-1).</summary>
  public IReadOnlyList<FacetCount> ExpiresDates { get; init; } = [];

  /// <summary>The documents without tags of any kind (SEARCH-23), counted without the picked tags.</summary>
  public long Untagged { get; init; }

  /// <summary>How long the index took to answer, in milliseconds.</summary>
  public long TookMs { get; init; }

  /// <summary>A result with no counts, for <paramref name="interval"/>.</summary>
  public static SheetFacetResult Empty(HistogramInterval interval) => new([], [], [], [], null, new UploadHistogram(interval, []));
}