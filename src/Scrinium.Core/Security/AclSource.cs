namespace Scrinium.Core.Security;

/// <summary>Where an ACL entry comes from (SEC-1).</summary>
public enum AclSource
{
  /// <summary>Someone with Manage set it in the inspector or through the ACL API.</summary>
  Person = 1,

  /// <summary>The upload defaults: the uploader's Manage, or the default group's Read.</summary>
  UploadDefault = 2,

  /// <summary>A tag rule (SEC-5); not used yet.</summary>
  Rule = 3,
}