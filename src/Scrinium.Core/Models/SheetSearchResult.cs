namespace Scrinium.Core.Models;

/// <summary>One page of search hits and the total number of matching bundles.</summary>
/// <param name="Total">How many bundles match in all, across every page.</param>
/// <param name="Hits">The hits of the requested page (one per bundle), in result order.</param>
public sealed record SheetSearchResult(long Total, IReadOnlyList<SheetSearchHit> Hits)
{
  /// <summary>A result with no matches.</summary>
  public static SheetSearchResult Empty { get; } = new(0, []);

  /// <summary>How many sheets (not bundles) match in all, or <c>null</c> when the index didn't count them.</summary>
  public long? MatchingSheetTotal { get; init; }

  /// <summary>
  /// <c>true</c> when the index stopped counting and <see cref="MatchingSheetTotal"/> is a lower bound:
  /// at least that many sheets match.
  /// </summary>
  public bool MatchingSheetTotalIsLowerBound { get; init; }

  /// <summary>How long the index took to answer, in milliseconds (its own time, without the round trip).</summary>
  public long TookMs { get; init; }
}