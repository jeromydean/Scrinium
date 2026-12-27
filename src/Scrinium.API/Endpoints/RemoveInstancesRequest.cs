namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/admin/health/instances/remove</c> (ADMIN-7).</summary>
/// <param name="InstanceIds">The instances to remove; those still running are skipped.</param>
public sealed record RemoveInstancesRequest(IReadOnlyList<string>? InstanceIds);