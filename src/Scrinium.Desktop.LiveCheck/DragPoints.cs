using Avalonia;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Where the real-window check presses, moves and releases the mouse (DOCK-1), in screen pixels. Pure, so
/// the points can be tested without a screen.
/// </summary>
public static class DragPoints
{
  /// <summary>The middle of <paramref name="area"/>: dropping a tab there docks it into that pane.</summary>
  public static PixelPoint Center(PixelRect area) => new(area.X + (area.Width / 2), area.Y + (area.Height / 2));

  /// <summary>
  /// A point <paramref name="inset"/> pixels inside the right edge of <paramref name="area"/>, halfway down:
  /// dropping a tab there splits the pane.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="inset"/> is negative or not inside the area.</exception>
  public static PixelPoint RightEdge(PixelRect area, int inset)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(inset);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(inset, area.Width);
    return new PixelPoint(area.Right - 1 - inset, area.Y + (area.Height / 2));
  }

  /// <summary>
  /// A point on <paramref name="screen"/> that is <paramref name="gap"/> pixels away from
  /// <paramref name="window"/>, so a tab dropped there floats in its own window: to the right of the
  /// window if there is room, else to its left, else below it; <c>null</c> when the window leaves no room.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="gap"/> is zero or negative.</exception>
  public static PixelPoint? Outside(PixelRect window, PixelRect screen, int gap)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gap);
    int middleY = Math.Clamp(window.Y + (window.Height / 3), screen.Y, screen.Bottom - 1);
    if (window.Right + gap < screen.Right)
    {
      return new PixelPoint(window.Right + gap, middleY);
    }

    if (window.X - gap >= screen.X)
    {
      return new PixelPoint(window.X - gap, middleY);
    }

    if (window.Bottom + gap < screen.Bottom)
    {
      return new PixelPoint(Math.Clamp(window.X + (window.Width / 2), screen.X, screen.Right - 1), window.Bottom + gap);
    }

    return null;
  }

  /// <summary>
  /// The points a drag moves through from <paramref name="from"/> to <paramref name="to"/>, in
  /// <paramref name="steps"/> even steps; the last point is <paramref name="to"/>.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is zero or negative.</exception>
  public static IReadOnlyList<PixelPoint> Path(PixelPoint from, PixelPoint to, int steps)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
    List<PixelPoint> points = new(steps);
    for (int i = 1; i <= steps; i++)
    {
      points.Add(new PixelPoint(from.X + ((to.X - from.X) * i / steps), from.Y + ((to.Y - from.Y) * i / steps)));
    }

    return points;
  }
}