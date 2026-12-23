namespace Scrinium.Client.Api.Health;

/// <summary>The jobs one processing worker holds (ADMIN-1).</summary>
/// <param name="InstanceId">The processing worker's instance id.</param>
/// <param name="Jobs">How many jobs it holds.</param>
public sealed record InstanceJobs(string InstanceId, int Jobs);