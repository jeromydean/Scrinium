namespace Scrinium.Client.Api;

/// <summary>One ACL entry of a bundle (SEC-1), as <c>GET /api/bundles/{id}/access</c> returns it.</summary>
/// <param name="PrincipalId">The person or group.</param>
/// <param name="Kind"><see cref="UserKind"/> or <see cref="GroupKind"/>.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c> (<see cref="AccessLevels"/>).</param>
/// <param name="Source"><see cref="PersonSource"/>, <see cref="UploadDefaultSource"/> or <c>rule</c>.</param>
/// <param name="CreatedAt">When the entry was made or last changed.</param>
public sealed record BundleAccessEntry(Guid PrincipalId, string Kind, string DisplayName, string Level, string Source, DateTimeOffset CreatedAt)
{
  /// <summary>The kind of a person.</summary>
  public const string UserKind = "user";

  /// <summary>The kind of a group.</summary>
  public const string GroupKind = "group";

  /// <summary>The kind of a role (entries made by rules; a person can't add one).</summary>
  public const string RoleKind = "role";

  /// <summary>The source of an entry someone with Manage set.</summary>
  public const string PersonSource = "person";

  /// <summary>The source of the upload defaults.</summary>
  public const string UploadDefaultSource = "upload_default";
}