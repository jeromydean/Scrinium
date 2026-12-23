using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Walks the bundles in key order for a search index rebuild's backfill (ADMIN-1).</summary>
public interface ISearchRebuildSource
{
  /// <summary>The number of sheets now stored.</summary>
  Task<long> CountSheetsAsync(CancellationToken ct = default);

  /// <summary>The number of bundles now stored that have sheets: only those are in the index (an empty bundle has no document there).</summary>
  Task<long> CountBundlesAsync(CancellationToken ct = default);

  /// <summary>Up to <paramref name="count"/> bundle ids after <paramref name="after"/> (or from the first), in key order.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1.</exception>
  Task<IReadOnlyList<Identity>> NextBundleIdsAsync(Identity? after, int count, CancellationToken ct = default);
}