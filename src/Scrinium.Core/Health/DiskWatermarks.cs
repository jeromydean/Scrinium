namespace Scrinium.Core.Health;

/// <summary>The search cluster's three disk watermarks (ADMIN-1).</summary>
/// <param name="Low">Above it no new shards go to the node.</param>
/// <param name="High">Above it shards move away from the node.</param>
/// <param name="FloodStage">Above it the node's indexes turn read-only: changes fail.</param>
public sealed record DiskWatermarks(DiskWatermark Low, DiskWatermark High, DiskWatermark FloodStage)
{
  /// <summary>OpenSearch's defaults.</summary>
  public static DiskWatermarks Default { get; } = new(DiskWatermark.Percent(85), DiskWatermark.Percent(90), DiskWatermark.Percent(95));

  /// <summary>The highest watermark a disk has reached.</summary>
  public DiskLevel LevelOf(long usedBytes, long freeBytes)
  {
    if (FloodStage.IsReachedBy(usedBytes, freeBytes))
    {
      return DiskLevel.FloodStage;
    }

    if (High.IsReachedBy(usedBytes, freeBytes))
    {
      return DiskLevel.High;
    }

    return Low.IsReachedBy(usedBytes, freeBytes) ? DiskLevel.Low : DiskLevel.Fine;
  }
}