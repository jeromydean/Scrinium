using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// Who gets access to a new upload (decision 10): the uploading person gets Manage and the configured default
/// group gets Read, both from <see cref="AclSource.UploadDefault"/>. With no default group a person's document
/// is private to them. A service gets no entry for itself. Roles are never copied onto an ACL.
/// </summary>
public static class UploadDefaults
{
  /// <summary>Returns a person's new bundle's entries: theirs (Manage), then the default group's (Read) when there is one.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="uploaderId"/> is null.</exception>
  public static IReadOnlyList<AccessEntry> For(Identity uploaderId, Identity? defaultGroupId)
  {
    ArgumentNullException.ThrowIfNull(uploaderId);
    AccessEntry uploader = new(PrincipalTokens.ForUser(uploaderId), AccessLevel.Manage, AclSource.UploadDefault);
    return defaultGroupId is null ? [uploader] : [uploader, GroupRead(defaultGroupId)];
  }

  /// <summary>Returns a service's new bundle's single entry: the group's Read.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="groupId"/> is null.</exception>
  public static IReadOnlyList<AccessEntry> ForService(Identity groupId)
  {
    ArgumentNullException.ThrowIfNull(groupId);
    return [GroupRead(groupId)];
  }

  private static AccessEntry GroupRead(Identity groupId) => new(PrincipalTokens.ForGroup(groupId), AccessLevel.Read, AclSource.UploadDefault);
}