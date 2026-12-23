namespace Scrinium.Client.Api.Health;

/// <summary>One search node (ADMIN-1).</summary>
/// <param name="Name">The node's name.</param>
/// <param name="Roles">Its roles.</param>
/// <param name="HeapUsedPercent">Java heap in use, 0 to 100.</param>
/// <param name="DiskUsedBytes">Disk used.</param>
/// <param name="DiskFreeBytes">Disk free.</param>
public sealed record SearchNodeInfo(
  string Name,
  IReadOnlyList<string> Roles,
  int HeapUsedPercent,
  long DiskUsedBytes,
  long DiskFreeBytes);