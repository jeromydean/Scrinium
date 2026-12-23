using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/search-cluster</c> (ADMIN-1).</summary>
/// <param name="Name">The cluster's name.</param>
/// <param name="Health"><c>green</c>, <c>yellow</c> or <c>red</c>.</param>
/// <param name="DataNodes">Nodes that hold data.</param>
/// <param name="Nodes">Every node.</param>
/// <param name="Shards">The shard copies of Scrinium's indexes; an unassigned one says why in plain words.</param>
public sealed record SearchClusterResponse(string Name, string Health, int DataNodes, IReadOnlyList<SearchNode> Nodes, IReadOnlyList<SearchShard> Shards)
{
  /// <summary>Builds the response.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="cluster"/> is null.</exception>
  public static SearchClusterResponse From(SearchClusterView cluster)
  {
    ArgumentNullException.ThrowIfNull(cluster);
    return new SearchClusterResponse(cluster.Name, HealthNames.Of(cluster.Health), cluster.DataNodes, cluster.Nodes, cluster.Shards);
  }
}