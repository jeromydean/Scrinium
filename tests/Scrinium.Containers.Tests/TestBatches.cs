using Scrinium.Core.Models;

namespace Scrinium.Containers.Tests;

/// <summary>Index updates as the indexer sends them: the sheets, and the entry of each of their bundles (SEARCH-24).</summary>
public static class TestBatches
{
  /// <summary>The update that writes <paramref name="sheets"/>, which must be all the sheets of their bundles.</summary>
  public static SearchIndexBatch Of(IEnumerable<SheetIndexEntry> sheets)
  {
    List<SheetIndexEntry> entries = [.. sheets];
    return new SearchIndexBatch(entries, [], []) { Bundles = BundleIndexEntry.FromSheets(entries) };
  }
}