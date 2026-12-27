namespace Scrinium.Core.Models;

/// <summary>One page of search hits and the total number of matching bundles.</summary>
/// <param name="Total">How many bundles match in all, across every page.</param>
/// <param name="Hits">The hits of the requested page (one per bundle), in result order.</param>
public sealed record SheetSearchResult(long Total, IReadOnlyList<SheetSearchHit> Hits)
{
  /// <summary>A result with no matches.</summary>
  public static SheetSearchResult Empty { get; } = new(0, []);

  /// <summary>How long the index took to answer, in milliseconds (its own time over all its requests, without the round trips).</summary>
  public long TookMs { get; init; }

  /// <summary>How long the caller waited for the index, network included, over all its requests; <c>null</c> when it wasn't asked.</summary>
  public TimeSpan? RoundTrip { get; init; }
}