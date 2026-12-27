namespace Scrinium.API.Endpoints;

/// <summary>The answer of <c>POST /api/admin/health/instances/remove</c> (ADMIN-7).</summary>
/// <param name="Removed">How many instances were removed.</param>
public sealed record RemoveInstancesResponse(int Removed);