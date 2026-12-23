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
  /// Applies <see cref="AclEdit"/> to the bundle's entries. The change, its <c>BundleIndexed</c> and its
  /// <c>BundleAccessChanged</c> commit in one transaction; an edit that changes nothing sends neither.
  /// </summary>
  Task<BundleAccessResult> ReplaceAsync(Identity bundleId, AccessCaller caller, IReadOnlyList<AclEditRequestEntry> entries, IReadOnlyCollection<string> removed, CancellationToken ct = default);
}