using Scrinium.Core.Interfaces;
using Scrinium.Core.Uploads;

namespace Scrinium.API.Endpoints;

/// <summary>Maps <c>GET /api/status/index</c> (UI-29): whether the search index has caught up. Any signed-in user.</summary>
public static class StatusEndpoints
{
  /// <summary>Maps the endpoints.</summary>
  public static void MapStatusEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/status/index", GetIndexStatusAsync).RequireAuthorization();
  }

  private static async Task<IResult> GetIndexStatusAsync(HttpContext context, IIndexStatusService indexStatus)
  {
    IndexStatus status = await indexStatus.GetAsync(context.RequestAborted);
    return Results.Ok(new IndexStatusResponse(status.PendingChanges, status.FailedChanges, status.UpToDate, status.NeedsRebuild));
  }
}