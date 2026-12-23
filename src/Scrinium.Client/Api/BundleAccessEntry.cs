namespace Scrinium.Client.Api;

/// <summary>One ACL entry of a bundle (SEC-1), as <c>GET /api/bundles/{id}/access</c> returns it.</summary>
/// <param name="PrincipalId">The person or group.</param>
/// <param name="Kind"><see cref="UserKind"/> or <see cref="GroupKind"/>.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c> (<see cref="AccessLevels"/>).</param>
/// <param name="Source"><see cref="PersonSource"/>, <see cref="UploadDefaultSource"/>, <see cref="TagGrantSource"/> or <see cref="TagHandOffSource"/>.</param>
/// <param name="CreatedAt">When the entry was made or last changed.</param>
/// <param name="Id">The row's id (POC-5b: hand-off rows are removed by it).</param>
/// <param name="TagId">For tag rows, the Access tag; else <c>null</c>.</param>
/// <param name="TagName">For tag rows, the Access tag's name, or <c>null</c>.</param>
/// <param name="Editable">Whether the row may be changed or removed here (tag grant rows may not: remove the tag instead).</param>
public sealed record BundleAccessEntry(
  Guid PrincipalId,
  string Kind,
  string DisplayName,
  string Level,
  string Source,
  DateTimeOffset CreatedAt,
  Guid Id = default,
  Guid? TagId = null,
  string? TagName = null,
  bool Editable = true)
{
  /// <summary>The source of a row an Access tag grants while it is on the document (POC-5b).</summary>
  public const string TagGrantSource = "tag_grant";

  /// <summary>The source of the Read an Access tag left after it was removed (POC-5b).</summary>
  public const string TagHandOffSource = "tag_hand_off";

  /// <summary><c>true</c> for a person's or upload default's row (one per principal), <c>false</c> for a tag's.</summary>
  public bool IsDirect => Source is not (TagGrantSource or TagHandOffSource);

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