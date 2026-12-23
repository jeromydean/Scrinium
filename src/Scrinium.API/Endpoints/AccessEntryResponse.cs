using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>One ACL row as <c>GET /api/bundles/{id}/access</c> returns it (rows per source, POC-5b).</summary>
/// <param name="Id">The row's id (<c>removeRows</c> in a <c>PUT</c> names hand-off rows by it).</param>
/// <param name="PrincipalId">The principal.</param>
/// <param name="Kind"><c>user</c> or <c>group</c> (older entries may name others).</param>
/// <param name="DisplayName">The principal's name, or its provider id when it has none.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c>.</param>
/// <param name="Source"><c>person</c>, <c>upload_default</c>, <c>tag_grant</c> or <c>tag_hand_off</c>.</param>
/// <param name="TagId">For tag rows, the Access tag; else <c>null</c>.</param>
/// <param name="TagName">For tag rows, the Access tag's name (<c>null</c> when it is gone).</param>
/// <param name="Editable">Whether a <c>PUT</c> may change or remove the row: direct and hand-off rows yes, tag grant rows no (remove the tag instead).</param>
/// <param name="CreatedAt">When the row was made or last changed.</param>
public sealed record AccessEntryResponse(
  Guid Id,
  Guid PrincipalId,
  string Kind,
  string DisplayName,
  string Level,
  string Source,
  Guid? TagId,
  string? TagName,
  bool Editable,
  DateTimeOffset CreatedAt)
{
  /// <summary>Maps a row, its principal (null when the principal is gone) and its tag (null for direct rows or a gone tag) to JSON.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  public static AccessEntryResponse? From(Acl entry, Principal? principal, Tag? tag = null)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (!PrincipalTokens.TryParse(entry.PrincipalToken, out PrincipalKind kind, out Core.ValueObjects.Identity id))
    {
      return null;
    }

    string name = principal is null ? id.Value.ToString() : string.IsNullOrWhiteSpace(principal.DisplayName) ? principal.ExternalId : principal.DisplayName;
    return new AccessEntryResponse(
      entry.Id.Value,
      id.Value,
      AccessLevelNames.Of(kind),
      name,
      AccessLevelNames.Of(entry.Level),
      AccessLevelNames.Of(entry.Source),
      entry.SourceTagId?.Value,
      entry.SourceTagId is null ? null : tag?.Name,
      entry.Source != AclSource.TagGrant,
      entry.CreatedAt);
  }
}
