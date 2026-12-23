using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/me</c> (POC-4): the caller's principal, name and permissions, so the client shows only what
/// the caller may use (e.g. the Admin area for <c>system.health</c>). Any signed-in caller.
/// </summary>
public static class MeEndpoints
{
  /// <summary>Maps the endpoint.</summary>
  public static void MapMeEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/me", GetAsync).RequireAuthorization();
  }

  private static async Task<IResult> GetAsync(HttpContext context, ICurrentPrincipal caller, IPrincipalRepository principals)
  {
    if (!caller.IsResolved)
    {
      return Results.Unauthorized();
    }

    Principal? principal = (await principals.GetByIdsAsync([caller.PrincipalId], context.RequestAborted)).SingleOrDefault();
    List<string> permissions = caller.Permissions.Order(StringComparer.Ordinal).ToList();
    return Results.Ok(new MeResponse(caller.PrincipalId.Value, principal?.DisplayName ?? string.Empty, permissions));
  }
}