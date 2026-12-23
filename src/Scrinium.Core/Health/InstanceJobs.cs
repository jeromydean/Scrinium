namespace Scrinium.Core.Health;

/// <summary>How many jobs one processing worker holds (ADMIN-1); the id matches its heartbeat.</summary>
/// <param name="InstanceId">The processing worker's instance id.</param>
/// <param name="Jobs">The jobs it holds with a live lease.</param>
public sealed record InstanceJobs(string InstanceId, int Jobs);