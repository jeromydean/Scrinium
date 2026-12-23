namespace Scrinium.Core.Security;

/// <summary>What an ACL entry lets its principal do with a bundle (SEC-1). Each level includes those below it.</summary>
public enum AccessLevel
{
  /// <summary>Find, view and download the bundle's sheets.</summary>
  Read = 1,

  /// <summary>Also upload into the bundle, and promote or move its sheets.</summary>
  Write = 2,

  /// <summary>Also delete the bundle or its sheets (RET-1).</summary>
  Delete = 3,

  /// <summary>Also change the bundle's ACL.</summary>
  Manage = 4,
}