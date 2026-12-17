using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Identity-aware search projection. Every sheet is indexed with only its own fields; root sheets
/// also carry their ACL tokens. Searches join each sheet to its root and keep only sheets whose
/// root grants one of the caller's tokens.
/// </summary>
public interface ISearchService
{
  /// <summary>
  /// Searches sheets whose root sheet is visible to any of <paramref name="tokens"/> and returns one
  /// page of hits plus the total match count. No tokens returns <see cref="SheetSearchResult.Empty"/>.
  /// </summary>
  /// <param name="query">The user's words; all must match. Blank matches every visible sheet.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="offset">How many hits to skip (0 or more).</param>
  /// <param name="limit">The most hits to return (1 or more).</param>
  /// <param name="ct">Cancels the search.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="offset"/> is negative or <paramref name="limit"/> is below 1.</exception>
  Task<SheetSearchResult> SearchSheetsAsync(string query, IEnumerable<string> tokens, int offset, int limit, CancellationToken ct = default);

  /// <summary>Indexes one sheet. A root sheet is indexed with its <see cref="Sheet.AllowedAccessTokens"/>.</summary>
  Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Removes one sheet from the index.</summary>
  Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default);
}