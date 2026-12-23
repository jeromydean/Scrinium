namespace Scrinium.Core.Access;

/// <summary>How a read or change of a bundle's ACL ended.</summary>
public enum BundleAccessStatus
{
  /// <summary>Done.</summary>
  Ok = 1,

  /// <summary>The bundle doesn't exist, or the caller has no entry on it and no <c>access.manage-any</c>.</summary>
  NotFound = 2,

  /// <summary>The caller sees the bundle but has neither Manage on it nor <c>access.manage-any</c>.</summary>
  Forbidden = 3,

  /// <summary>A listed principal doesn't exist, or is not a user or group.</summary>
  UnknownPrincipal = 4,

  /// <summary>The edit breaks a rule (<see cref="BundleAccessResult.EditError"/>).</summary>
  Refused = 5,
}