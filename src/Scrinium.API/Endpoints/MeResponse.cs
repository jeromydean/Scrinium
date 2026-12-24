using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The JSON of <c>GET /api/me</c>. It shows the access in effect: groups and roles come from the caller's resolved
/// token, so it never lists a role the API doesn't honour yet (UI-33).
/// </summary>
/// <param name="PrincipalId">The caller's principal id.</param>
/// <param name="DisplayName">The caller's name as the identity provider gave it.</param>
/// <param name="Permissions">The permissions of the caller's roles (see <c>Permissions</c>), sorted.</param>
/// <param name="Email">The caller's email, or <c>null</c>.</param>
/// <param name="Provider">The configured name of the caller's identity provider, or <c>null</c> when none matches.</param>
/// <param name="Groups">The caller's groups by name, then id; empty for a service.</param>
/// <param name="Roles">The caller's roles in the order of <see cref="DefaultRoles.All"/>; empty for a service.</param>
/// <param name="AccessCheckedAt">When the caller's token was resolved into groups and roles (UTC).</param>
public sealed record MeResponse(
  Guid PrincipalId,
  string DisplayName,
  IReadOnlyList<string> Permissions,
  string? Email,
  string? Provider,
  IReadOnlyList<MeGroupResponse> Groups,
  IReadOnlyList<MeRoleResponse> Roles,
  DateTimeOffset AccessCheckedAt)
{
  /// <summary>Returns the ids of the groups in <paramref name="tokens"/> (the caller's own tokens).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static IReadOnlyList<Identity> GroupIdsOf(IReadOnlyList<string> tokens) => IdsOf(tokens, PrincipalKind.Group);

  /// <summary>Builds the answer about <paramref name="caller"/>. It names only groups the caller is in.</summary>
  /// <param name="caller">The resolved caller.</param>
  /// <param name="principals">The caller's own principal and those of their groups (<see cref="GroupIdsOf"/>).</param>
  /// <param name="mappings">The current role mappings.</param>
  /// <param name="roleKeyOf">Returns the key of a role principal, or <c>null</c>.</param>
  /// <param name="provider">The name of the caller's identity provider, or <c>null</c>.</param>
  /// <exception cref="ArgumentNullException">A required argument is null.</exception>
  public static MeResponse From(
    ICurrentPrincipal caller,
    IReadOnlyCollection<Principal> principals,
    IReadOnlyCollection<RoleMapping> mappings,
    Func<Identity, string?> roleKeyOf,
    string? provider)
  {
    ArgumentNullException.ThrowIfNull(caller);
    ArgumentNullException.ThrowIfNull(principals);
    ArgumentNullException.ThrowIfNull(mappings);
    ArgumentNullException.ThrowIfNull(roleKeyOf);

    Principal? self = principals.FirstOrDefault(p => p.Id == caller.PrincipalId);
    HashSet<Identity> groupIds = [.. GroupIdsOf(caller.Tokens)];
    List<Principal> groups = principals
      .Where(p => groupIds.Contains(p.Id))
      .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
      .ThenBy(p => p.Id.Value)
      .ToList();

    Dictionary<string, Identity> roleIds = new(StringComparer.Ordinal);
    foreach (Identity roleId in IdsOf(caller.Tokens, PrincipalKind.Role))
    {
      if (roleKeyOf(roleId) is { } key)
      {
        roleIds[key] = roleId;
      }
    }

    List<MeRoleResponse> roles = [];
    foreach (RoleDefinition role in DefaultRoles.All)
    {
      if (roleIds.TryGetValue(role.Key, out Identity? roleId))
      {
        HashSet<Identity> mapped = [.. mappings.Where(m => m.RoleId == roleId).Select(m => m.PrincipalId)];
        roles.Add(new MeRoleResponse(role.Key, role.DisplayName, groups.Where(g => mapped.Contains(g.Id)).Select(g => g.DisplayName).ToList()));
      }
    }

    return new MeResponse(
      caller.PrincipalId.Value,
      self?.DisplayName ?? string.Empty,
      caller.Permissions.Order(StringComparer.Ordinal).ToList(),
      self?.Email,
      provider,
      groups.Select(g => new MeGroupResponse(g.Id.Value, g.DisplayName)).ToList(),
      roles,
      caller.ResolvedAt);
  }

  private static List<Identity> IdsOf(IReadOnlyList<string> tokens, PrincipalKind kind)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    List<Identity> ids = [];
    foreach (string token in tokens)
    {
      if (PrincipalTokens.TryParse(token, out PrincipalKind parsed, out Identity id) && parsed == kind)
      {
        ids.Add(id);
      }
    }

    return ids;
  }
}