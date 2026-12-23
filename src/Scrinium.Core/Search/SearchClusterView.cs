namespace Scrinium.Core.Search;

/// <summary>The OpenSearch cluster as an admin sees it (ADMIN-1).</summary>
/// <param name="Name">The cluster's name.</param>
/// <param name="Health">Its health colour.</param>
/// <param name="Nodes">Its nodes.</param>
/// <param name="Shards">The shard copies of Scrinium's indexes.</param>
public sealed record SearchClusterView(string Name, IndexHealth Health, IReadOnlyList<SearchNode> Nodes, IReadOnlyList<SearchShard> Shards)
{
  /// <summary>The number of nodes that hold data.</summary>
  public int DataNodes => Nodes.Count(n => n.IsDataNode);
}