using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// Lays the filter panel's groups out in as many equal columns as fit (UI-44), from one up to one per group. The groups
/// keep their order, and which column a group is in depends only on the width, never on the groups' heights: a list that
/// grows ("Show all") pushes down what is below it, and nothing jumps to another column under the mouse.
/// </summary>
public sealed class FilterColumnsPanel : Panel
{
  /// <summary>The narrowest a column gets while there is more than one.</summary>
  public const double MinColumnWidth = 210;

  /// <summary>The widest a column gets, so the counts stay near their labels.</summary>
  public const double MaxColumnWidth = 320;

  /// <summary>The space between columns.</summary>
  public const double ColumnGap = 24;

  /// <summary>The space between groups in a column.</summary>
  public const double RowGap = 18;

  /// <summary>Returns how many columns fit in a width: at least 1, at most one per group.</summary>
  /// <param name="width">The available width.</param>
  /// <param name="groups">The number of groups.</param>
  public static int ColumnCount(double width, int groups) =>
    (int)Math.Clamp(Math.Floor((width + ColumnGap) / (MinColumnWidth + ColumnGap)), 1, Math.Max(groups, 1));

  /// <summary>Returns the column of a group: the groups in order, spread evenly over the columns.</summary>
  /// <param name="group">The group's position, from 0.</param>
  /// <param name="groups">The number of groups.</param>
  /// <param name="columns">The number of columns.</param>
  public static int ColumnOf(int group, int groups, int columns) => group * columns / groups;

  /// <summary>Returns the width of each column.</summary>
  /// <param name="width">The available width.</param>
  /// <param name="columns">The number of columns.</param>
  public static double ColumnWidth(double width, int columns)
  {
    double share = Math.Max((width - ((columns - 1) * ColumnGap)) / columns, 0);
    return columns == 1 ? share : Math.Min(share, MaxColumnWidth);
  }

  protected override Size MeasureOverride(Size availableSize)
  {
    double width = double.IsInfinity(availableSize.Width) ? MaxColumnWidth : availableSize.Width;
    double columnWidth = ColumnWidth(width, ColumnCount(width, Children.Count));
    foreach (Control child in Children)
    {
      child.Measure(new Size(columnWidth, double.PositiveInfinity));
    }

    return new Size(width, Place(width, null));
  }

  protected override Size ArrangeOverride(Size finalSize)
  {
    Place(finalSize.Width, (child, area) => child.Arrange(area));
    return finalSize;
  }

  // Goes through the groups' places and returns the tallest column's height.
  private double Place(double width, Action<Control, Rect>? place)
  {
    int columns = ColumnCount(width, Children.Count);
    double columnWidth = ColumnWidth(width, columns);
    double[] heights = new double[columns];
    for (int i = 0; i < Children.Count; i++)
    {
      Control child = Children[i];
      int column = ColumnOf(i, Children.Count, columns);
      double top = heights[column] > 0 ? heights[column] + RowGap : 0;
      place?.Invoke(child, new Rect(column * (columnWidth + ColumnGap), top, columnWidth, child.DesiredSize.Height));
      heights[column] = top + child.DesiredSize.Height;
    }

    return heights.Max();
  }
}