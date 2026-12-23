namespace Scrinium.Client.Api;

/// <summary>Who the caller is, as <c>GET /api/me</c> returns it (POC-4): the client shows only what they may use.</summary>
/// <param name="PrincipalId">The caller's principal id.</param>
/// <param name="DisplayName">Their name.</param>
/// <param name="Permissions">Their permissions, e.g. <c>system.health</c>.</param>
public sealed record UserProfile(Guid PrincipalId, string DisplayName, IReadOnlyList<string> Permissions)
{
  /// <summary>Viewing the System status and Search index pages (ADMIN-1).</summary>
  public const string SystemHealth = "system.health";

  /// <summary>Rebuilding the index, changing its settings and retrying dead letters (ADMIN-1).</summary>
  public const string SystemMaintain = "system.maintain";

  /// <summary>Keeping the tag and document type lists in Settings (POC-5, the Records manager).</summary>
  public const string MetadataManage = "metadata.manage";

  /// <summary>Keeping the Access tags in Settings (POC-5b, the Access administrator).</summary>
  public const string AccessTagsManage = "access-tags.manage";

  /// <summary><c>true</c> when the caller has <paramref name="permission"/>.</summary>
  public bool Has(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);
}