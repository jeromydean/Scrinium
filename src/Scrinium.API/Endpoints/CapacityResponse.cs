using Scrinium.Core.Health;
using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>Disk and database size in <c>GET /api/admin/health</c> (ADMIN-1). Blob storage space isn't reported (ADMIN-3).</summary>
/// <param name="Nodes">The search cluster's data nodes; empty when OpenSearch didn't answer.</param>
/// <param name="LowWatermark">The low disk watermark, e.g. <c>85%</c>; <c>null</c> when unknown.</param>
/// <param name="HighWatermark">The high disk watermark; <c>null</c> when unknown.</param>
/// <param name="FloodStageWatermark">The flood-stage disk watermark; <c>null</c> when unknown.</param>
/// <param name="DatabaseBytes">The database's size, or <c>null</c> when unknown.</param>
/// <param name="LargestTables">Its largest tables, largest first.</param>
public sealed record CapacityResponse(
  IReadOnlyList<NodeDiskResponse> Nodes,
  string? LowWatermark,
  string? HighWatermark,
  string? FloodStageWatermark,
  long? DatabaseBytes,
  IReadOnlyList<TableSizeResponse> LargestTables)
{
  /// <summary>Maps the snapshot's capacity parts.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is null.</exception>
  public static CapacityResponse From(HealthSnapshot snapshot)
  {
    ArgumentNullException.ThrowIfNull(snapshot);
    DiskWatermarks? marks = snapshot.Search?.Watermarks;
    DiskWatermarks levels = marks ?? DiskWatermarks.Default;
    IReadOnlyList<SearchNode> nodes = snapshot.Search?.Cluster?.Nodes ?? [];
    return new CapacityResponse(
      nodes
        .Where(n => n.IsDataNode)
        .Select(n => new NodeDiskResponse(
          n.Name,
          n.DiskUsedBytes,
          n.DiskFreeBytes,
          n.DiskUsedBytes + n.DiskFreeBytes == 0 ? 0 : Math.Round(n.DiskUsedBytes * 100.0 / (n.DiskUsedBytes + n.DiskFreeBytes), 1),
          HealthNames.Of(levels.LevelOf(n.DiskUsedBytes, n.DiskFreeBytes))))
        .ToList(),
      marks?.Low.ToString(),
      marks?.High.ToString(),
      marks?.FloodStage.ToString(),
      snapshot.Database?.TotalBytes,
      snapshot.Database?.LargestTables.Select(t => new TableSizeResponse(t.Name, t.Bytes)).ToList() ?? []);
  }
}