namespace Scrinium.Core.Search;

/// <summary>One shard copy of a Scrinium index (ADMIN-1).</summary>
/// <param name="Index">The concrete index.</param>
/// <param name="Shard">The shard number.</param>
/// <param name="Primary"><c>true</c> for the primary, <c>false</c> for a replica.</param>
/// <param name="State"><c>STARTED</c>, <c>INITIALIZING</c>, <c>RELOCATING</c> or <c>UNASSIGNED</c>.</param>
/// <param name="Node">The node holding it, or <c>null</c> when unassigned.</param>
/// <param name="UnassignedReason">Why it isn't placed, in plain words where known; <c>null</c> when placed.</param>
public sealed record SearchShard(string Index, int Shard, bool Primary, string State, string? Node, string? UnassignedReason);