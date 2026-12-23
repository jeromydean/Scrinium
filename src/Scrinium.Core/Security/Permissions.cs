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

  /// <summary>View System status and Search index in the admin area (ADMIN-1).</summary>
  public const string SystemHealth = "system.health";

  /// <summary>Rebuild the search index, change its settings and retry dead letters (ADMIN-1).</summary>
  public const string SystemMaintain = "system.maintain";

  /// <summary>Upload as a machine (the Import service): the document gets the service's default group, never the service.</summary>
  public const string UploadsService = "uploads.service";

  /// <summary>Keep the lists of tags and document types (POC-5). Grants no document content and no Write on any document.</summary>
  public const string MetadataManage = "metadata.manage";

  /// <summary>Create Access tags and set their grants and delegation (POC-5b). Grants no document content.</summary>
  public const string AccessTagsManage = "access-tags.manage";

  /// <summary>Every permission.</summary>
  public static IReadOnlyList<string> All { get; } =
    [DocumentsUpload, UploadsViewAll, UploadsRetryAll, AccessManageAny, RolesManage, SystemHealth, SystemMaintain, UploadsService, MetadataManage, AccessTagsManage];
}