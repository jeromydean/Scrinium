using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// Lays the quick filter row out on one line (UI-46): the filter buttons that fit, then More and Clear filters, which always
/// have their place. The last filter buttons give way first. A button without a place is put out of sight, still measured,
/// so it comes back as soon as there is room. A filter that no document uses is hidden and doesn't count (WORK-1).
/// </summary>
public sealed class QuickFilterPanel : Panel
{
  /// <summary>The space between buttons.</summary>
  public const double Gap = 6;

  private const double OutOfSight = -10_000;

  /// <summary>How many filter buttons have a place.</summary>
  public int ShownCount { get; private set; } = int.MaxValue;

  /// <summary>Raised when <see cref="ShownCount"/> changed, during the layout.</summary>
  public event EventHandler? ShownCountChanged;

  /// <summary>Returns how many of the filter buttons fit before the last buttons.</summary>
  /// <param name="buttons">The filter buttons' widths, in order.</param>
  /// <param name="tail">The width kept for the buttons after them.</param>
  /// <param name="width">The row's width.</param>
  /// <exception cref="ArgumentNullException"><paramref name="buttons"/> is null.</exception>
  public static int CountFitting(IReadOnlyList<double> buttons, double tail, double width)
  {
    ArgumentNullException.ThrowIfNull(buttons);
    double used = tail;
    for (int i = 0; i < buttons.Count; i++)
    {
      used += buttons[i] + Gap;
      if (used > width)
      {
        return i;
      }
    }

    return buttons.Count;
  }

  protected override Size MeasureOverride(Size availableSize)
  {
    double height = 0;
    double width = 0;
    foreach (Control child in Children)
    {
      child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
      height = Math.Max(height, child.DesiredSize.Height);
      width += child.IsVisible ? child.DesiredSize.Width + Gap : 0;
    }

    return new Size(Math.Min(Math.Max(width - Gap, 0), availableSize.Width), height);
  }

  protected override Size ArrangeOverride(Size finalSize)
  {
    List<QuickFilterButton> buttons = Children.OfType<QuickFilterButton>().Where(b => b.IsVisible).ToList();
    List<Control> tail = Children.Where(c => c is not QuickFilterButton && c.IsVisible).ToList();
    double tailWidth = tail.Sum(c => c.DesiredSize.Width) + (Math.Max(tail.Count - 1, 0) * Gap);
    int shown = CountFitting(buttons.Select(b => b.DesiredSize.Width).ToList(), tailWidth, finalSize.Width);
    double x = 0;
    for (int i = 0; i < buttons.Count; i++)
    {
      Size size = buttons[i].DesiredSize;
      buttons[i].Arrange(new Rect(i < shown ? x : OutOfSight, 0, size.Width, finalSize.Height));
      x += i < shown ? size.Width + Gap : 0;
    }

    foreach (Control child in tail)
    {
      child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
      x += child.DesiredSize.Width + Gap;
    }

    if (shown != ShownCount)
    {
      ShownCount = shown;
      ShownCountChanged?.Invoke(this, EventArgs.Empty);
    }

    return finalSize;
  }
}