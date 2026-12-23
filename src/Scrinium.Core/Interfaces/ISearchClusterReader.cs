using Scrinium.Core.Health;
using Scrinium.Core.Search;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads what the search index and its cluster hold, for the admin pages (ADMIN-1).</summary>
public interface ISearchClusterReader
{
  /// <summary>What a concrete index holds, or <c>null</c> when it doesn't exist.</summary>
  Task<SearchIndexStats?> GetIndexStatsAsync(string index, CancellationToken ct = default);

  /// <summary>The cluster's health, nodes and the shards of the indexes named <c>&lt;alias&gt;*</c>.</summary>
  Task<SearchClusterView> GetClusterAsync(CancellationToken ct = default);

  /// <summary>The cluster's disk watermarks: set ones, else OpenSearch's defaults.</summary>
  Task<DiskWatermarks> GetDiskWatermarksAsync(CancellationToken ct = default);
}