namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/stats/stage-times</c> returns (ADMIN-1).</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day (today).</param>
/// <param name="Stages">One row per stage that finished, in processing order.</param>
public sealed record StageTimes(DateOnly From, DateOnly To, IReadOnlyList<StageTimeStats> Stages);