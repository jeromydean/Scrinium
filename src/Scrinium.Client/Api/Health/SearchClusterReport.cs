namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/search-cluster</c> returns (ADMIN-1).</summary>
/// <param name="Name">The cluster's name.</param>
/// <param name="Health"><c>green</c>, <c>yellow</c> or <c>red</c>.</param>
/// <param name="DataNodes">How many data nodes.</param>
/// <param name="Nodes">Its nodes.</param>
/// <param name="Shards">The shards of Scrinium's indexes.</param>
public sealed record SearchClusterReport(
  string Name,
  string Health,
  int DataNodes,
  IReadOnlyList<SearchNodeInfo> Nodes,
  IReadOnlyList<SearchShardInfo> Shards);