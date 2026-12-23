using Scrinium.API.Authentication;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>Maps <c>GET /api/admin/health</c> (ADMIN-1): the API's checks and every process's heartbeat. Needs <c>system.health</c>.</summary>
public static class AdminHealthEndpoints
{
  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminHealthEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/admin/health").RequirePermission(Permissions.SystemHealth);
    group.MapGet("", GetAsync);
  }

  private static async Task<IResult> GetAsync(HttpContext context, ISystemHealthService health)
  {
    HealthSnapshot snapshot = await health.GetSnapshotAsync(context.RequestAborted);
    return Results.Ok(new AdminHealthResponse(
      snapshot.CheckedAt,
      snapshot.ApiChecks.Select(DependencyCheckResponse.From).ToList(),
      snapshot.Instances.Select(InstanceResponse.From).ToList()));
  }
}