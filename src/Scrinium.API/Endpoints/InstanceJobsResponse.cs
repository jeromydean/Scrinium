namespace Scrinium.API.Endpoints;

/// <summary>The jobs one processing worker holds (ADMIN-1); the id matches its heartbeat.</summary>
/// <param name="InstanceId">The processing worker's instance id.</param>
/// <param name="Jobs">How many jobs it holds.</param>
public sealed record InstanceJobsResponse(string InstanceId, int Jobs);