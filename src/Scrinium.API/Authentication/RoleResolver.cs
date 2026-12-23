using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>
/// Gives a caller their roles (POC-3 slice 2): a person has User plus the roles mapped to their groups; a
/// service has the roles mapped to it, never User. Permissions are the union of the roles' permissions.
/// </summary>
public sealed class RoleResolver : IRoleResolver
{
  private readonly IRoleMappingRepository _mappings;
  private readonly AccessDirectory _directory;

  /// <summary>Creates the resolver.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public RoleResolver(IRoleMappingRepository mappings, AccessDirectory directory)
  {
    ArgumentNullException.ThrowIfNull(mappings);
    ArgumentNullException.ThrowIfNull(directory);
    _mappings = mappings;
    _directory = directory;
  }

  /// <inheritdoc />
  public async Task<RoleSet> ResolveAsync(Identity principalId, PrincipalKind kind, IReadOnlyCollection<Identity> groupIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(principalId);
    ArgumentNullException.ThrowIfNull(groupIds);

    IReadOnlyCollection<Identity> targets = kind == PrincipalKind.Service ? [principalId] : groupIds;
    List<Identity> roleIds = [.. await _mappings.GetRoleIdsAsync(targets, ct)];
    if (kind == PrincipalKind.User)
    {
      roleIds.Insert(0, _directory.UserRoleId);
    }
    else
    {
      // Configuration can't map User, and admins can't either; this keeps services out of it regardless.
      roleIds.Remove(_directory.UserRoleId);
    }

    List<Identity> distinct = roleIds.Distinct().ToList();
    IReadOnlySet<string> permissions = DefaultRoles.PermissionsOf(distinct.Select(_directory.RoleKeyOf).OfType<string>());
    return new RoleSet(distinct, permissions);
  }
}