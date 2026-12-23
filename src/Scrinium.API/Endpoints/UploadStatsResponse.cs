namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/stats/uploads</c>.</summary>
/// <param name="From">The first day, in the asked time zone.</param>
/// <param name="To">The last day (today).</param>
/// <param name="Days">One row per day, oldest first.</param>
public sealed record UploadStatsResponse(DateOnly From, DateOnly To, IReadOnlyList<UploadDayResponse> Days);