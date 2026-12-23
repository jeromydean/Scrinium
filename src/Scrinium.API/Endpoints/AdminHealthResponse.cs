namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/health</c> (ADMIN-1).</summary>
/// <param name="CheckedAt">When the snapshot was taken (UTC).</param>
/// <param name="Checks">The API's own dependency checks, run live (or from the last 10 s).</param>
/// <param name="Instances">Every process's last heartbeat.</param>
public sealed record AdminHealthResponse(DateTime CheckedAt, IReadOnlyList<DependencyCheckResponse> Checks, IReadOnlyList<InstanceResponse> Instances);