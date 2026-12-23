using Microsoft.Extensions.Options;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Health;

namespace Scrinium.API.Endpoints;

/// <summary>Maps <c>GET /api/admin/processing</c> (ADMIN-1): the processing queue, stuck jobs and failures by reason. Needs <c>system.health</c>.</summary>
public static class AdminProcessingEndpoints
{
  /// <summary>Maps the endpoint.</summary>
  public static void MapAdminProcessingEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/admin/processing", GetAsync).RequirePermission(Permissions.SystemHealth);
  }

  private static async Task<IResult> GetAsync(HttpContext context, IProcessingQueueReader queue, IOptions<HealthOptions> options, TimeProvider timeProvider) =>
    Results.Ok(ProcessingBacklogResponse.From(await queue.GetAsync(timeProvider.GetUtcNow().UtcDateTime, options.Value.Thresholds, context.RequestAborted)));
}