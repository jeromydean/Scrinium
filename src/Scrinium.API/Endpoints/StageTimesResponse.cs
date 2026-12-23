namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/stats/stage-times</c>.</summary>
/// <param name="From">The first day, in the asked time zone.</param>
/// <param name="To">The last day (today).</param>
/// <param name="Stages">One row per stage that finished in the period, in processing order.</param>
public sealed record StageTimesResponse(DateOnly From, DateOnly To, IReadOnlyList<StageTimeResponse> Stages);