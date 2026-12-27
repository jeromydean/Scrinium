using Scrinium.API.Authentication;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Health;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/admin/health</c> (ADMIN-1): the API's checks, every process's heartbeat, the problems, the queues
/// and capacity, and the searches this process answered (ADMIN-4); and <c>GET /api/admin/health/summary</c>, the problem counts for the status bar. Both need <c>system.health</c>.
/// <c>POST /api/admin/health/instances/remove</c> (ADMIN-7) removes processes that aren't running; it needs <c>system.maintain</c>.
/// </summary>
public static class AdminHealthEndpoints
{
  /// <summary>The most instances one request may remove.</summary>
  public const int MaxRemovedInstances = 500;

  /// <summary>The answer when the removal request doesn't name instances properly.</summary>
  public const string BadRemovalDetail = "Give instanceIds: 1 to 500 instance ids, none of them blank.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapAdminHealthEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/admin/health").RequirePermission(Permissions.SystemHealth);
    group.MapGet("", GetAsync);
    group.MapGet("/summary", GetSummaryAsync);
    app.MapPost("/api/admin/health/instances/remove", RemoveInstancesAsync).RequirePermission(Permissions.SystemMaintain);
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

  private static async Task<IResult> RemoveInstancesAsync(HttpContext context, RemoveInstancesRequest? request, InstanceRemovalService removals)
  {
    if (request?.InstanceIds is not { Count: > 0 and <= MaxRemovedInstances } ids || ids.Any(string.IsNullOrWhiteSpace))
    {
      return Results.Problem(BadRemovalDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    return Results.Ok(new RemoveInstancesResponse(await removals.RemoveAsync(ids, context.RequestAborted)));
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