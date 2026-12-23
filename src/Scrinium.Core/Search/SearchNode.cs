namespace Scrinium.Core.Search;

/// <summary>One OpenSearch node (ADMIN-1).</summary>
/// <param name="Name">The node's name.</param>
/// <param name="Roles">Its roles, e.g. <c>data</c>, <c>cluster_manager</c>.</param>
/// <param name="HeapUsedPercent">Java heap in use, 0 to 100.</param>
/// <param name="DiskUsedBytes">Disk used on its data path.</param>
/// <param name="DiskFreeBytes">Disk free on its data path.</param>
public sealed record SearchNode(string Name, IReadOnlyList<string> Roles, int HeapUsedPercent, long DiskUsedBytes, long DiskFreeBytes)
{
  /// <summary><c>true</c> when the node holds data (it can be given shards).</summary>
  public bool IsDataNode => Roles.Any(r => r.StartsWith("data", StringComparison.Ordinal));
}