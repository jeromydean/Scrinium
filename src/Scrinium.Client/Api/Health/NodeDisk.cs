namespace Scrinium.Client.Api.Health;

/// <summary>One search node's disk (ADMIN-1).</summary>
/// <param name="Name">The node's name.</param>
/// <param name="UsedBytes">Disk used.</param>
/// <param name="FreeBytes">Disk free.</param>
/// <param name="UsedPercent">Disk used, 0 to 100.</param>
/// <param name="Level">The highest watermark reached: <c>fine</c>, <c>low</c>, <c>high</c> or <c>flood-stage</c>.</param>
public sealed record NodeDisk(
  string Name,
  long UsedBytes,
  long FreeBytes,
  double UsedPercent,
  string Level);