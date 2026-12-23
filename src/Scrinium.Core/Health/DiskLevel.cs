namespace Scrinium.Core.Health;

/// <summary>The highest disk watermark a node has reached (ADMIN-1).</summary>
public enum DiskLevel
{
  /// <summary>Below the low watermark.</summary>
  Fine = 0,

  /// <summary>At or above the low watermark.</summary>
  Low = 1,

  /// <summary>At or above the high watermark.</summary>
  High = 2,

  /// <summary>At or above the flood stage.</summary>
  FloodStage = 3,
}