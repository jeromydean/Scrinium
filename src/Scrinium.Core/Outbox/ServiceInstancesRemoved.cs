namespace Scrinium.Core.Outbox;

/// <summary>The payload of <c>ServiceInstancesRemoved</c> (ADMIN-7): the processes an admin removed from System status.</summary>
/// <param name="InstanceIds">The ids of the instances whose heartbeats were deleted.</param>
public sealed record ServiceInstancesRemoved(IReadOnlyList<string> InstanceIds);