using Scrinium.Core.Search;

namespace Scrinium.Core.Health;

/// <summary>The search index and its cluster as the problems list needs them (ADMIN-1).</summary>
/// <param name="LiveIndex">The concrete index behind the alias, or <c>null</c> when there is none yet.</param>
/// <param name="Live">What the live index holds, or <c>null</c> when it couldn't be read.</param>
/// <param name="StoredSheets">The sheets in PostgreSQL.</param>
/// <param name="StoredBundles">The bundles in PostgreSQL that have sheets (only those are in the index).</param>
/// <param name="Replicas">The live index's replicas, or <c>null</c> when unknown.</param>
/// <param name="Cluster">The cluster, or <c>null</c> when it couldn't be read.</param>
/// <param name="Watermarks">The cluster's disk watermarks, or <c>null</c> when they couldn't be read.</param>
/// <param name="ActiveRebuild">The rebuild running or waiting, or <c>null</c>.</param>
/// <param name="LatestRebuild">The newest rebuild of all, or <c>null</c>.</param>
public sealed record SearchHealth(
  string? LiveIndex,
  SearchIndexStats? Live,
  long StoredSheets,
  long StoredBundles,
  int? Replicas,
  SearchClusterView? Cluster,
  DiskWatermarks? Watermarks,
  SearchIndexRebuild? ActiveRebuild,
  SearchIndexRebuild? LatestRebuild)
{
  /// <summary>Up to this many bundles the index's bundle count is exact (OpenSearch's highest cardinality precision).</summary>
  public const long ExactBundleCountUpTo = 40_000;
}