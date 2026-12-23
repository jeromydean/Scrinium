namespace Scrinium.Client.Api.Health;

/// <summary>Disk and database size (ADMIN-1).</summary>
/// <param name="Nodes">The search cluster's data nodes; empty when OpenSearch didn't answer.</param>
/// <param name="LowWatermark">The low disk watermark, e.g. <c>85%</c>, or <c>null</c>.</param>
/// <param name="HighWatermark">The high disk watermark, or <c>null</c>.</param>
/// <param name="FloodStageWatermark">The flood-stage disk watermark, or <c>null</c>.</param>
/// <param name="DatabaseBytes">The database's size, or <c>null</c>.</param>
/// <param name="LargestTables">Its largest tables, largest first.</param>
public sealed record CapacityReport(
  IReadOnlyList<NodeDisk> Nodes,
  string? LowWatermark,
  string? HighWatermark,
  string? FloodStageWatermark,
  long? DatabaseBytes,
  IReadOnlyList<TableSize> LargestTables);