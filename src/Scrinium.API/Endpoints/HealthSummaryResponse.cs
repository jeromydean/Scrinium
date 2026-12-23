namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/health/summary</c> (ADMIN-1), for the status bar's badge.</summary>
/// <param name="CheckedAt">When the snapshot was taken (UTC).</param>
/// <param name="Critical">Critical problems.</param>
/// <param name="Warning">Warnings.</param>
public sealed record HealthSummaryResponse(DateTime CheckedAt, int Critical, int Warning);