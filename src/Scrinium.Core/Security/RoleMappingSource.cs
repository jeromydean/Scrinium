namespace Scrinium.Core.Security;

/// <summary>Where a role mapping comes from.</summary>
public enum RoleMappingSource
{
  /// <summary>The deployment configuration (<c>Authentication:RoleMappings</c>): read-only in the API.</summary>
  Configuration = 1,

  /// <summary>An admin with <see cref="Permissions.RolesManage"/>, through the API.</summary>
  Admin = 2,
}