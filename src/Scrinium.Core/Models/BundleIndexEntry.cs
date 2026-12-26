using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// Everything the search index stores about one bundle as a whole (SEARCH-24): the entries of its sheets, from which
/// the bundle's own index entry is made. Searches, facets and totals run on these, one per bundle.
/// </summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="Sheets">The entries of its sheets in position order; never empty.</param>
public sealed record BundleIndexEntry(Identity BundleId, IReadOnlyList<SheetIndexEntry> Sheets)
{
  /// <summary>
  /// Makes one entry per bundle from <paramref name="sheets"/>, which must hold every sheet of each bundle:
  /// an entry is written whole, so a sheet left out here would be missing from its bundle's entry.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is null.</exception>
  public static IReadOnlyList<BundleIndexEntry> FromSheets(IEnumerable<SheetIndexEntry> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    return sheets
      .GroupBy(e => e.Sheet.BundleId)
      .Select(g => new BundleIndexEntry(g.Key, g.OrderBy(e => e.Sheet.Position).ThenBy(e => e.Sheet.Id.Value).ToList()))
      .ToList();
  }
}