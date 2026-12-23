namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/health/summary</c> returns: the problem counts for the status bar's badge (ADMIN-1).</summary>
/// <param name="CheckedAt">When the API took the snapshot (UTC).</param>
/// <param name="Critical">Critical problems.</param>
/// <param name="Warning">Warnings.</param>
public sealed record HealthSummary(DateTime CheckedAt, int Critical, int Warning);