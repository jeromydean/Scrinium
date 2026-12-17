namespace Scrinium.Core.Models;

/// <summary>One page of search hits and the total number of matches.</summary>
/// <param name="Total">How many sheets match in all, across every page.</param>
/// <param name="Hits">The hits of the requested page, in result order.</param>
public sealed record SheetSearchResult(long Total, IReadOnlyList<SheetSearchHit> Hits)
{
  /// <summary>A result with no matches.</summary>
  public static SheetSearchResult Empty { get; } = new(0, []);
}