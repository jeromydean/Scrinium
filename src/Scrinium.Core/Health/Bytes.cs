using System.Globalization;

namespace Scrinium.Core.Health;

/// <summary>Writes sizes for admins (ADMIN-1).</summary>
public static class Bytes
{
  private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

  /// <summary>"1.5 GB", "980 KB" or "12 B" (1024-based).</summary>
  public static string Format(long bytes)
  {
    double value = Math.Max(0, bytes);
    int unit = 0;
    while (value >= 1024 && unit < Units.Length - 1)
    {
      value /= 1024;
      unit++;
    }

    string number = unit == 0 || value >= 100
      ? Math.Round(value).ToString("0", CultureInfo.InvariantCulture)
      : value.ToString("0.#", CultureInfo.InvariantCulture);
    return number + " " + Units[unit];
  }
}