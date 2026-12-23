using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>
/// The principals the configuration names, resolved once at startup by <see cref="AccessSetupService"/>:
/// each role's principal, the default upload group and each service's default group.
/// </summary>
public sealed class AccessDirectory
{
  private Snapshot? _snapshot;

  /// <summary><c>true</c> once startup has filled the directory.</summary>
  public bool IsReady => _snapshot is not null;

  /// <summary>The User role's principal id; every signed-in person has it.</summary>
  public Identity UserRoleId => Current.UserRoleId;

  /// <summary>The group that gets Read on new uploads, or <c>null</c>.</summary>
  public Identity? DefaultGroupId => Current.DefaultGroupId;

  /// <summary>Returns the role key of the role principal <paramref name="roleId"/>, or <c>null</c>.</summary>
  public string? RoleKeyOf(Identity roleId)
  {
    ArgumentNullException.ThrowIfNull(roleId);
    return Current.RoleKeys.GetValueOrDefault(roleId);
  }

  /// <summary>Returns the role principal id of <paramref name="role"/>.</summary>
  /// <exception cref="ArgumentException">The role is not one of <see cref="DefaultRoles"/>.</exception>
  public Identity RoleIdOf(RoleDefinition role)
  {
    ArgumentNullException.ThrowIfNull(role);
    foreach (KeyValuePair<Identity, string> entry in Current.RoleKeys)
    {
      if (entry.Value == role.Key)
      {
        return entry.Key;
      }
    }

    throw new ArgumentException($"Role {role.Key} has no principal.", nameof(role));
  }

  /// <summary>Returns the group that gets Read on what the service <paramref name="servicePrincipalId"/> uploads: its own default, else the system default, else <c>null</c>.</summary>
  public Identity? DefaultGroupFor(Identity servicePrincipalId)
  {
    ArgumentNullException.ThrowIfNull(servicePrincipalId);
    return Current.ServiceDefaults.GetValueOrDefault(servicePrincipalId) ?? Current.DefaultGroupId;
  }

  /// <summary>Fills the directory; called once at startup (again only by tests).</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public void Set(IReadOnlyDictionary<Identity, string> roleKeys, Identity? defaultGroupId, IReadOnlyDictionary<Identity, Identity> serviceDefaults)
  {
    ArgumentNullException.ThrowIfNull(roleKeys);
    ArgumentNullException.ThrowIfNull(serviceDefaults);
    Identity userRoleId = roleKeys.FirstOrDefault(e => e.Value == DefaultRoles.User.Key).Key
      ?? throw new ArgumentException("The User role must have a principal.", nameof(roleKeys));
    _snapshot = new Snapshot(new Dictionary<Identity, string>(roleKeys), userRoleId, defaultGroupId, new Dictionary<Identity, Identity>(serviceDefaults));
  }

  private Snapshot Current => _snapshot ?? throw new InvalidOperationException("The access directory is filled at startup and isn't ready yet.");

  private sealed record Snapshot(
    IReadOnlyDictionary<Identity, string> RoleKeys,
    Identity UserRoleId,
    Identity? DefaultGroupId,
    IReadOnlyDictionary<Identity, Identity> ServiceDefaults);
}