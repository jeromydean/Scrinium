namespace Scrinium.Core.Search;

/// <summary>One layer's calls in a bucket (ADMIN-4). Totals, not averages, so any span averages correctly.</summary>
/// <param name="Count">How many succeeded.</param>
/// <param name="Failed">How many failed; they are in neither <paramref name="Count"/> nor <paramref name="TotalMs"/>.</param>
/// <param name="TotalMs">How long the successful ones took together, in milliseconds.</param>
public sealed record SearchLayerTotals(long Count, long Failed, double TotalMs)
{
  /// <summary>No calls.</summary>
  public static SearchLayerTotals Zero { get; } = new(0, 0, 0);
}