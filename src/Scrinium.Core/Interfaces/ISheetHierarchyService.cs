using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Re-organizes bundles by promoting and demoting sheets.</summary>
public interface ISheetHierarchyService
{
  /// <summary>
  /// Promotes a child sheet to a root that starts its own bundle. The new root gets a copy of its old
  /// root's ACL, so nobody's access changes, and the old bundle's later sheets move up one position.
  /// The promoted sheet gets a new document number.
  /// </summary>
  /// <param name="sheetId">The child sheet to promote.</param>
  /// <param name="tokens">The caller's access tokens; one must grant access to the sheet's bundle.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <exception cref="KeyNotFoundException">The sheet does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to the sheet's bundle.</exception>
  /// <exception cref="InvalidOperationException">The sheet is already a root.</exception>
  Task PromoteAsync(Identity sheetId, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Demotes a root sheet without children to the last child of another bundle. Its own ACL rows are
  /// removed: from then on the new root's ACL decides access. Its document number is retired.
  /// </summary>
  /// <param name="sheetId">The root sheet to demote.</param>
  /// <param name="newRootId">The root sheet of the bundle to join.</param>
  /// <param name="tokens">The caller's access tokens; they must grant access to both bundles.</param>
  /// <param name="ct">Cancellation token.</param>
  /// <exception cref="KeyNotFoundException">Either sheet does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">The caller has no access to one of the bundles.</exception>
  /// <exception cref="InvalidOperationException">The sheet is not a root, or it has children.</exception>
  /// <exception cref="ArgumentException"><paramref name="newRootId"/> is the sheet itself or is not a root.</exception>
  Task DemoteAsync(Identity sheetId, Identity newRootId, IEnumerable<string> tokens, CancellationToken ct = default);
}