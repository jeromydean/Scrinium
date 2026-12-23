using Scrinium.Core.Access;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads and changes a bundle's ACL for someone with Manage on it or <c>access.manage-any</c> (SEC-1).
/// </summary>
public interface IBundleAccessService
{
  /// <summary>Returns the bundle's entries.</summary>
  Task<BundleAccessResult> GetAsync(Identity bundleId, AccessCaller caller, CancellationToken ct = default);

  /// <summary>
  /// Applies <see cref="AclEdit"/> to the bundle's rows. The change, its <c>BundleIndexed</c> and its
  /// <c>BundleAccessChanged</c> commit in one transaction; an edit that changes nothing sends neither.
  /// </summary>
  /// <param name="bundleId">The bundle.</param>
  /// <param name="caller">Who asks.</param>
  /// <param name="entries">The direct rows the person sets.</param>
  /// <param name="removed">Tokens of direct rows from other sources to remove.</param>
  /// <param name="removedRows">
  /// Ids of rows to remove: a hand-off row goes, a direct row goes as if removed by token, a tag grant row refuses the
  /// edit (<see cref="AclEditError.FromTag"/>); an id that isn't one of the bundle's rows is ignored.
  /// </param>
  /// <param name="ct">Cancels the work.</param>
  Task<BundleAccessResult> ReplaceAsync(Identity bundleId, AccessCaller caller, IReadOnlyList<AclEditRequestEntry> entries, IReadOnlyCollection<string> removed, IReadOnlyCollection<Identity> removedRows, CancellationToken ct = default);
}