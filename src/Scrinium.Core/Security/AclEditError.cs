namespace Scrinium.Core.Security;

/// <summary>Why an ACL edit was refused.</summary>
public enum AclEditError
{
  /// <summary>The same principal is listed twice.</summary>
  ListedTwice = 1,

  /// <summary>A principal is both listed and removed.</summary>
  ListedAndRemoved = 2,

  /// <summary>The edit would remove the bundle's last Manage entry.</summary>
  LastManage = 3,

  /// <summary>The edit would change or remove a row an Access tag gives; removing the tag takes it back (POC-5b).</summary>
  FromTag = 4,
}