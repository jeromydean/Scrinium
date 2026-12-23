namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/stats/uploads</c> returns (ADMIN-1).</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day (today).</param>
/// <param name="Days">One row per day, oldest first.</param>
public sealed record UploadStats(DateOnly From, DateOnly To, IReadOnlyList<UploadDayStats> Days);