using Scrinium.API.Authentication;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Health;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/admin/health</c> (ADMIN-1): the API's checks, every process's heartbeat, the problems, the queues
/// and capacity, and the searches this process answered (ADMIN-4); and <c>GET /api/admin/health/summary</c>, the problem counts for the status bar. Needs <c>system.health</c>.
/// </summary>
public static class AdminHealthEndpoints
{
  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminHealthEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/admin/health").RequirePermission(Permissions.SystemHealth);
    group.MapGet("", GetAsync);
    group.MapGet("/summary", GetSummaryAsync);
  }

  private static async Task<IResult> GetAsync(HttpContext context, ISystemHealthService health, SearchActivity searches, HeartbeatIdentity identity)
  {
    HealthSnapshot snapshot = await health.GetSnapshotAsync(context.RequestAborted);
    return Results.Ok(new AdminHealthResponse(
      snapshot.CheckedAt,
      snapshot.ApiChecks.Select(DependencyCheckResponse.From).ToList(),
      snapshot.Instances.Select(InstanceResponse.From).ToList(),
      health.ProblemsOf(snapshot).Select(HealthProblemResponse.From).ToList(),
      snapshot.LatestAppliedMigration,
      snapshot.Outbox.Select(OutboxConsumerResponse.From).ToList(),
      ProcessingBacklogResponse.From(snapshot.Processing),
      CapacityResponse.From(snapshot),
      SearchActivityResponse.From(searches.Read(), identity)));
  }

  private static async Task<IResult> GetSummaryAsync(HttpContext context, ISystemHealthService health)
  {
    HealthSnapshot snapshot = await health.GetSnapshotAsync(context.RequestAborted);
    IReadOnlyList<HealthProblem> problems = health.ProblemsOf(snapshot);
    return Results.Ok(new HealthSummaryResponse(
      snapshot.CheckedAt,
      problems.Count(p => p.Severity == HealthProblemSeverity.Critical),
      problems.Count(p => p.Severity == HealthProblemSeverity.Warning)));
  }
}