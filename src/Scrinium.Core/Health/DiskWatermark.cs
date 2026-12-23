using System.Globalization;

namespace Scrinium.Core.Health;

/// <summary>
/// One of OpenSearch's disk watermarks (ADMIN-1): a share of the disk in use (<c>85%</c> or <c>0.85</c>) or an
/// amount of free space left (<c>100gb</c>). A node reaches it when its use is at least the share, or its free
/// space is at most the amount.
/// </summary>
/// <param name="UsedPercent">The share in use, 0 to 100, or <c>null</c> for an amount.</param>
/// <param name="FreeBytes">The free space, or <c>null</c> for a share.</param>
public sealed record DiskWatermark(double? UsedPercent, long? FreeBytes)
{
  private static readonly (string Unit, long Factor)[] Units =
  [
    ("pb", 1L << 50),
    ("tb", 1L << 40),
    ("gb", 1L << 30),
    ("mb", 1L << 20),
    ("kb", 1L << 10),
    ("b", 1L),
  ];

  /// <summary>A share of the disk.</summary>
  public static DiskWatermark Percent(double usedPercent) => new(usedPercent, null);

  /// <summary>An amount of free space.</summary>
  public static DiskWatermark Free(long freeBytes) => new(null, freeBytes);

  /// <summary>Reads a watermark setting, or returns <c>null</c> when it can't be read.</summary>
  public static DiskWatermark? Parse(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    string text = value.Trim().ToLowerInvariant();
    if (text.EndsWith('%'))
    {
      return double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) ? Percent(percent) : null;
    }

    foreach ((string unit, long factor) in Units)
    {
      if (text.EndsWith(unit, StringComparison.Ordinal)
        && double.TryParse(text[..^unit.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
      {
        return Free((long)(amount * factor));
      }
    }

    return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ratio) && ratio is >= 0 and <= 1
      ? Percent(ratio * 100)
      : null;
  }

  /// <summary><c>true</c> when a disk with <paramref name="usedBytes"/> used and <paramref name="freeBytes"/> free has reached this watermark.</summary>
  public bool IsReachedBy(long usedBytes, long freeBytes)
  {
    long total = usedBytes + freeBytes;
    if (UsedPercent is { } percent)
    {
      return total > 0 && usedBytes * 100.0 / total >= percent;
    }

    return FreeBytes is { } free && freeBytes <= free;
  }

  /// <summary>"85%" or "100 GB free".</summary>
  public override string ToString() =>
    UsedPercent is { } percent
      ? percent.ToString("0.#", CultureInfo.InvariantCulture) + "%"
      : Bytes.Format(FreeBytes ?? 0) + " free";
}