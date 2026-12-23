namespace Scrinium.Core.Security;

/// <summary>Scrinium's roles in POC-3 (slice 2). Each is stored as a role principal created at startup.</summary>
public static class DefaultRoles
{
  /// <summary>Every signed-in person has it; it adds no permission (searching and viewing follow ACLs).</summary>
  public static RoleDefinition User { get; } = new("user", "User", new HashSet<string>(StringComparer.Ordinal));

  /// <summary>Uploads documents.</summary>
  public static RoleDefinition Contributor { get; } = new("contributor", "Contributor", Set(Permissions.DocumentsUpload));

  /// <summary>Runs the system: sees and retries everyone's uploads; never reads content it has no ACL entry for.</summary>
  public static RoleDefinition SystemAdministrator { get; } =
    new("system-admin", "System administrator", Set(Permissions.UploadsViewAll, Permissions.UploadsRetryAll, Permissions.SystemHealth, Permissions.SystemMaintain));

  /// <summary>Manages access: repairs any bundle's ACL, manages role mappings and keeps the Access tags (POC-5b).</summary>
  public static RoleDefinition AccessAdministrator { get; } =
    new("access-admin", "Access administrator", Set(Permissions.AccessManageAny, Permissions.RolesManage, Permissions.AccessTagsManage));

  /// <summary>Keeps the lists of tags and document types (POC-5); reads and changes documents only through their ACLs.</summary>
  public static RoleDefinition RecordsManager { get; } = new("records-manager", "Records manager", Set(Permissions.MetadataManage));

  /// <summary>The Import service: uploads as a machine.</summary>
  public static RoleDefinition ImportService { get; } = new("import-service", "Import service", Set(Permissions.UploadsService));

  /// <summary>Every role.</summary>
  public static IReadOnlyList<RoleDefinition> All { get; } = [User, Contributor, SystemAdministrator, AccessAdministrator, RecordsManager, ImportService];

  /// <summary>Returns the role with <paramref name="key"/> (case ignored), or <c>null</c>.</summary>
  public static RoleDefinition? Find(string? key) =>
    key is null ? null : All.FirstOrDefault(r => string.Equals(r.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));

  /// <summary>Returns the union of the permissions of the roles with <paramref name="keys"/>; unknown keys add nothing.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="keys"/> is null.</exception>
  public static IReadOnlySet<string> PermissionsOf(IEnumerable<string> keys)
  {
    ArgumentNullException.ThrowIfNull(keys);
    HashSet<string> permissions = new(StringComparer.Ordinal);
    foreach (string key in keys)
    {
      if (Find(key) is { } role)
      {
        permissions.UnionWith(role.Permissions);
      }
    }

    return permissions;
  }

  private static HashSet<string> Set(params string[] permissions) => new(permissions, StringComparer.Ordinal);
}