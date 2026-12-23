using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>One ACL entry as <c>GET /api/bundles/{id}/access</c> returns it.</summary>
/// <param name="PrincipalId">The principal.</param>
/// <param name="Kind"><c>user</c> or <c>group</c> (older entries may name others).</param>
/// <param name="DisplayName">The principal's name, or its provider id when it has none.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c>.</param>
/// <param name="Source"><c>person</c>, <c>upload_default</c> or <c>rule</c>.</param>
/// <param name="CreatedAt">When the entry was made or last changed.</param>
public sealed record AccessEntryResponse(Guid PrincipalId, string Kind, string DisplayName, string Level, string Source, DateTimeOffset CreatedAt)
{
  /// <summary>Maps an entry and its principal (null when the principal is gone) to JSON.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  public static AccessEntryResponse? From(Acl entry, Principal? principal)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (!PrincipalTokens.TryParse(entry.PrincipalToken, out PrincipalKind kind, out Core.ValueObjects.Identity id))
    {
      return null;
    }

    string name = principal is null ? id.Value.ToString() : string.IsNullOrWhiteSpace(principal.DisplayName) ? principal.ExternalId : principal.DisplayName;
    return new AccessEntryResponse(id.Value, AccessLevelNames.Of(kind), name, AccessLevelNames.Of(entry.Level), AccessLevelNames.Of(entry.Source), entry.CreatedAt);
  }
}