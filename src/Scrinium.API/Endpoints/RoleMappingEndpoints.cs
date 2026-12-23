using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the role mapping endpoints (POC-3 slice 2), all needing <c>roles.manage</c>:
/// <c>GET /api/admin/role-mappings</c>, <c>POST</c> to add one and <c>DELETE /{id}</c> to remove an admin's one.
/// </summary>
public static class RoleMappingEndpoints
{
  /// <summary>The 400 detail for an unknown role or one that can't be mapped.</summary>
  public const string BadRoleDetail = "role must be one of contributor, system-admin, access-admin, records-manager and import-service.";

  /// <summary>The 400 detail when the principal is missing, unknown, or not a group or service.</summary>
  public const string BadPrincipalDetail = "principalId must name an existing group or service.";

  /// <summary>The 409 detail when the role is already mapped to the principal.</summary>
  public const string AlreadyMappedDetail = "The role is already mapped to this principal.";

  /// <summary>The 404 detail for an unknown mapping.</summary>
  public const string NotFoundDetail = "The role mapping was not found.";

  /// <summary>The 409 detail when deleting a configuration mapping.</summary>
  public const string ConfigurationDetail = "This mapping comes from the deployment configuration and can't be removed here.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapRoleMappingEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/admin/role-mappings").RequirePermission(Permissions.RolesManage);
    group.MapGet("", ListAsync);
    group.MapPost("", AddAsync);
    group.MapDelete("/{id:guid}", DeleteAsync);
  }

  private static async Task<IResult> ListAsync(HttpContext context, IRoleMappingRepository mappings, IPrincipalRepository principals, AccessDirectory access)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<RoleMapping> all = await mappings.ListAsync(ct);
    Dictionary<Identity, Principal> targets = (await principals.GetByIdsAsync(all.Select(m => m.PrincipalId).ToList(), ct)).ToDictionary(p => p.Id);
    List<RoleMappingResponse> items = [];
    foreach (RoleMapping mapping in all)
    {
      if (DefaultRoles.Find(access.RoleKeyOf(mapping.RoleId)) is { } role && targets.TryGetValue(mapping.PrincipalId, out Principal? target))
      {
        items.Add(RoleMappingResponse.From(mapping, role, target));
      }
    }

    return Results.Ok(items);
  }

  private static async Task<IResult> AddAsync(HttpContext context, RoleMappingRequest request, ICurrentPrincipal caller, IRoleMappingRepository mappings, IPrincipalRepository principals, AccessDirectory access)
  {
    CancellationToken ct = context.RequestAborted;
    RoleDefinition? role = DefaultRoles.Find(request.Role);
    if (role is null || role == DefaultRoles.User)
    {
      return Results.Problem(BadRoleDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    Principal? target = request.PrincipalId is { } id ? (await principals.GetByIdsAsync([Identity.FromGuid(id)], ct)).SingleOrDefault() : null;
    if (target is null || target.Kind is not (PrincipalKind.Group or PrincipalKind.Service))
    {
      return Results.Problem(BadPrincipalDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    RoleMapping? added = await mappings.AddAsync(access.RoleIdOf(role), target.Id, caller.PrincipalId, ct);
    return added is null
      ? Results.Problem(AlreadyMappedDetail, statusCode: StatusCodes.Status409Conflict)
      : Results.Created("/api/admin/role-mappings/" + Uri.EscapeDataString(added.Id.ToString()), RoleMappingResponse.From(added, role, target));
  }

  private static async Task<IResult> DeleteAsync(HttpContext context, IRoleMappingRepository mappings, Guid id)
  {
    CancellationToken ct = context.RequestAborted;
    RoleMapping? mapping = await mappings.FindAsync(Identity.FromGuid(id), ct);
    if (mapping is null)
    {
      return Results.Problem(NotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    if (mapping.Source == RoleMappingSource.Configuration)
    {
      return Results.Problem(ConfigurationDetail, statusCode: StatusCodes.Status409Conflict);
    }

    await mappings.DeleteAsync(mapping, ct);
    return Results.NoContent();
  }
}