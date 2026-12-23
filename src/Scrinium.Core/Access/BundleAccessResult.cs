using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.Core.Access;

/// <summary>The outcome of reading or changing a bundle's ACL.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Entries">The bundle's entries, oldest first, when <paramref name="Status"/> is <see cref="BundleAccessStatus.Ok"/>.</param>
/// <param name="EditError">Why an edit was refused, when <paramref name="Status"/> is <see cref="BundleAccessStatus.Refused"/>.</param>
public sealed record BundleAccessResult(BundleAccessStatus Status, IReadOnlyList<Acl> Entries, AclEditError? EditError = null)
{
  /// <summary>Ended without entries.</summary>
  public static BundleAccessResult Of(BundleAccessStatus status) => new(status, []);
}