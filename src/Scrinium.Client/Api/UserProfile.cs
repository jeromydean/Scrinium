namespace Scrinium.Client.Api;

/// <summary>Who the caller is, as <c>GET /api/me</c> returns it (POC-4): the client shows only what they may use.</summary>
/// <param name="PrincipalId">The caller's principal id.</param>
/// <param name="DisplayName">Their name.</param>
/// <param name="Permissions">Their permissions, e.g. <c>system.health</c>.</param>
/// <param name="Email">Their email, or <c>null</c>.</param>
/// <param name="Provider">The configured name of their identity provider, e.g. <c>keycloak</c>, or <c>null</c>.</param>
/// <param name="Groups">Their groups, by name.</param>
/// <param name="Roles">Their roles, the User role included.</param>
/// <param name="AccessCheckedAt">When the API resolved their token into groups and roles (UTC).</param>
public sealed record UserProfile(
  Guid PrincipalId,
  string DisplayName,
  IReadOnlyList<string> Permissions,
  string? Email,
  string? Provider,
  IReadOnlyList<UserGroup> Groups,
  IReadOnlyList<UserRole> Roles,
  DateTimeOffset AccessCheckedAt)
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