namespace Scrinium.Core.Health;

/// <summary>One process as the health page shows it (ADMIN-1): its last heartbeat and whether it runs.</summary>
/// <param name="Heartbeat">Its last heartbeat.</param>
/// <param name="State">Live, silent or stopped.</param>
/// <param name="Checks">Its own dependency checks from that heartbeat.</param>
public sealed record InstanceHealth(ServiceHeartbeat Heartbeat, InstanceState State, IReadOnlyList<CheckedDependency> Checks);