namespace Scrinium.Core.Security;

/// <summary>
/// The permission catalog (POC-3 slice 2). Roles grant permissions; code checks permissions, never role names.
/// No permission grants document content: reading follows ACLs only.
/// </summary>
public static class Permissions
{
  /// <summary>Upload documents as a person (the Contributor role).</summary>
  public const string DocumentsUpload = "documents.upload";

  /// <summary>See everyone's uploads on the Processing screen, without the file names of documents the caller can't read.</summary>
  public const string UploadsViewAll = "uploads.view-all";

  /// <summary>Retry anyone's failed upload, not only one's own.</summary>
  public const string UploadsRetryAll = "uploads.retry-all";

  /// <summary>Change the ACL of any bundle, to repair one nobody can manage (slice 3).</summary>
  public const string AccessManageAny = "access.manage-any";

  /// <summary>List, add and remove role mappings made by admins.</summary>
  public const string RolesManage = "roles.manage";

  /// <summary>See the system's health (reserved for POC-4).</summary>
  public const string SystemHealth = "system.health";

  /// <summary>Upload as a machine (the Import service): the document gets the service's default group, never the service.</summary>
  public const string UploadsService = "uploads.service";

  /// <summary>Every permission.</summary>
  public static IReadOnlyList<string> All { get; } =
    [DocumentsUpload, UploadsViewAll, UploadsRetryAll, AccessManageAny, RolesManage, SystemHealth, UploadsService];
}