namespace Scrinium.Core.Security;

/// <summary>
/// Where an ACL row comes from (SEC-1, POC-5b). A principal has at most one direct row (<see cref="Person"/> or
/// <see cref="UploadDefault"/>) plus one row per Access tag grant or hand-off on a bundle.
/// </summary>
public enum AclSource
{
  /// <summary>Someone with Manage set it in the inspector or through the ACL API (a direct row).</summary>
  Person = 1,

  /// <summary>The upload defaults: the uploader's Manage, or the default group's Read (a direct row).</summary>
  UploadDefault = 2,

  /// <summary>An Access tag's grant while the tag is on the bundle; it carries the grant's and the tag's ids. Not editable: removing the tag takes it back.</summary>
  TagGrant = 3,

  /// <summary>The Read a grant keeps after its tag was removed ("keep Read after hand-off"); it carries the grant's and the tag's ids.</summary>
  TagHandOff = 4,
}
