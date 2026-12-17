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
  /// <summary>Searches sheets whose root sheet is visible to any of <paramref name="tokens"/>. No tokens returns nothing.</summary>
  Task<IReadOnlyList<SheetSearchHit>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>Indexes one sheet. A root sheet is indexed with its <see cref="Sheet.AllowedAccessTokens"/>.</summary>
  Task IndexSheetAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Removes one sheet from the index.</summary>
  Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default);
}