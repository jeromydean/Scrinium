using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Identity-aware search projection. Every sheet is indexed with its own fields plus its bundle's
/// document number and its source file's name and metadata; root sheets also carry their ACL tokens.
/// Searches join each sheet to its root, keep only sheets whose root grants one of the caller's
/// tokens, and return one hit per bundle.
/// </summary>
public interface ISearchService
{
  /// <summary>
  /// Searches the bundles whose root sheet is visible to any of <paramref name="tokens"/> and returns one
  /// page of hits (one per bundle, its best-matching sheet) plus the total number of matching bundles.
  /// No tokens returns <see cref="SheetSearchResult.Empty"/>.
  /// </summary>
  /// <param name="request">The words, page and filters.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the search.</param>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The request's offset is negative or its limit is below 1.</exception>
  Task<SheetSearchResult> SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Writes one batch to the index: indexes every entry of <paramref name="upserts"/> (a root sheet with
  /// its <see cref="Sheet.AllowedAccessTokens"/>) and removes every sheet in <paramref name="deletes"/>.
  /// The changes become searchable within about a second, without an explicit commit. Sends nothing when
  /// both lists are empty.
  /// </summary>
  /// <param name="upserts">The sheets to index.</param>
  /// <param name="deletes">The ids of the sheets to remove; none of them may also be in <paramref name="upserts"/>.</param>
  /// <param name="ct">Cancels the update.</param>
  /// <exception cref="ArgumentNullException">A list is null.</exception>
  /// <exception cref="ArgumentException">A sheet is both indexed and removed.</exception>
  /// <exception cref="HttpRequestException">The index rejected the update.</exception>
  Task UpdateSheetsAsync(IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes, CancellationToken ct = default);
}