using Avalonia;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Which uploads-histogram bar holds a day, and where a real click lands on it (POC-6). The chart draws its columns
/// side by side across the whole width (no axes), so column <c>i</c> of <c>n</c> spans
/// <c>[i·width/n, (i+1)·width/n)</c>. Pure, so it can be tested without a window.
/// </summary>
public static class HistogramPoints
{
  /// <summary>How far above the chart's bottom edge the click lands: low enough to hit even a short column.</summary>
  public const double BottomInset = 4;

  /// <summary>The index of the bar whose period contains <paramref name="day"/>, or -1 when none does.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bars"/> is <c>null</c>.</exception>
  public static int IndexOf(IReadOnlyList<UploadHistogramBar> bars, DateOnly day)
  {
    ArgumentNullException.ThrowIfNull(bars);
    for (int i = 0; i < bars.Count; i++)
    {
      if (bars[i].Start <= day && day <= bars[i].End)
      {
        return i;
      }
    }

    return -1;
  }

  /// <summary>
  /// The middle of column <paramref name="index"/> of <paramref name="count"/>, <see cref="BottomInset"/> above the bottom
  /// of a chart of <paramref name="size"/>, in the chart's own coordinates.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// <paramref name="count"/> is zero or negative, <paramref name="index"/> is outside it, or the chart is too small to click.
  /// </exception>
  public static Point ColumnPoint(Size size, int index, int count)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
    ArgumentOutOfRangeException.ThrowIfNegative(index);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(size.Height, BottomInset, nameof(size));
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width, nameof(size));
    return new Point(size.Width * (index + 0.5) / count, size.Height - BottomInset);
  }
}