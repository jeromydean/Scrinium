namespace Scrinium.Client.Api.Health;

/// <summary>One shard (ADMIN-1).</summary>
/// <param name="Index">The concrete index.</param>
/// <param name="Shard">The shard number.</param>
/// <param name="Primary"><c>true</c> for the primary.</param>
/// <param name="State"><c>STARTED</c>, <c>INITIALIZING</c>, <c>RELOCATING</c> or <c>UNASSIGNED</c>.</param>
/// <param name="Node">The node holding it, or <c>null</c>.</param>
/// <param name="UnassignedReason">Why it isn't placed, or <c>null</c>.</param>
public sealed record SearchShardInfo(
  string Index,
  int Shard,
  bool Primary,
  string State,
  string? Node,
  string? UnassignedReason);