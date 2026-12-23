namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/admin/role-mappings</c>.</summary>
/// <param name="Role">The role's key, e.g. <c>contributor</c>; User can't be mapped.</param>
/// <param name="PrincipalId">A group or service principal (see the principals picker).</param>
public sealed record RoleMappingRequest(string? Role, Guid? PrincipalId);