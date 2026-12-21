using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Re-organizes bundles by moving sheets between them. Each move changes one sheet row.</summary>
public interface ISheetHierarchyService
{
  /// <summary>
  /// Moves a sheet out of its bundle into a new bundle of its own. The new bundle gets a new document
  /// number and a copy of the old bundle's ACL, so nobody's access changes. No other sheet moves.
  /// </summary>
  /// <param name="sheetId">The sheet to promote; any page of a bundle with more than one sheet.</param>
  /// <param name="tokens">The caller's access tokens; one must grant access to the sheet's bundle.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <returns>The id of the new bundle.</returns>
  /// <exception cref="KeyNotFoundException">The sheet does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to the sheet's bundle.</exception>
  /// <exception cref="InvalidOperationException">The sheet is the only sheet of its bundle, or another move of it committed first.</exception>
  Task<Identity> PromoteAsync(Identity sheetId, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Moves a sheet to the end of another bundle; from then on that bundle's ACL decides its access. A
  /// bundle left without sheets is deleted, with its ACL rows; its document number is retired. A bundle an
  /// unfinished upload will still add sheets to is kept, even when empty.
  /// </summary>
  /// <param name="sheetId">The sheet to move.</param>
  /// <param name="targetBundleId">The bundle to append the sheet to.</param>
  /// <param name="tokens">The caller's access tokens; they must grant access to both bundles.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <exception cref="KeyNotFoundException">The sheet or the target bundle does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to one of the bundles.</exception>
  /// <exception cref="ArgumentException">The sheet is already in <paramref name="targetBundleId"/>.</exception>
  /// <exception cref="InvalidOperationException">Another move of the sheet committed first.</exception>
  Task MoveToBundleAsync(Identity sheetId, Identity targetBundleId, IEnumerable<string> tokens, CancellationToken ct = default);
}