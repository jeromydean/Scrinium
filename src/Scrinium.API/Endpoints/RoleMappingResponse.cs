using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>A role mapping as <c>GET /api/admin/role-mappings</c> returns it (POC-3 slice 2).</summary>
/// <param name="Id">The mapping's id.</param>
/// <param name="Role">The role's key, e.g. <c>contributor</c>.</param>
/// <param name="RoleName">The role's display name.</param>
/// <param name="PrincipalId">The group or service that gets the role.</param>
/// <param name="PrincipalKind"><c>group</c> or <c>service</c>.</param>
/// <param name="PrincipalName">The group's or service's display name.</param>
/// <param name="Source"><c>configuration</c> (read-only) or <c>admin</c>.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="CreatedBy">Who made it; <c>null</c> for configuration mappings.</param>
public sealed record RoleMappingResponse(
  Guid Id,
  string Role,
  string RoleName,
  Guid PrincipalId,
  string PrincipalKind,
  string PrincipalName,
  string Source,
  DateTimeOffset CreatedAt,
  Guid? CreatedBy)
{
  /// <summary>Builds the response from a mapping, its role and its target.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static RoleMappingResponse From(RoleMapping mapping, RoleDefinition role, Principal target)
  {
    ArgumentNullException.ThrowIfNull(mapping);
    ArgumentNullException.ThrowIfNull(role);
    ArgumentNullException.ThrowIfNull(target);
    return new RoleMappingResponse(
      mapping.Id.Value,
      role.Key,
      role.DisplayName,
      target.Id.Value,
      target.Kind == Core.Security.PrincipalKind.Service ? "service" : "group",
      target.DisplayName,
      mapping.Source == RoleMappingSource.Configuration ? "configuration" : "admin",
      mapping.CreatedAt,
      mapping.CreatedBy?.Value);
  }
}