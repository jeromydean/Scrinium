using Avalonia;
using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The header or one row of the results table (UI-47). Every child names its column (<see cref="ColumnProperty"/>) and gets the
/// width <see cref="Layout"/> has for it; Title gets what is left, and the cells of a column that doesn't show are hidden. A child
/// without a column (the check box) keeps its own width at the start. A <see cref="ColumnResizeHandle"/> lies over its
/// column's movable edge.
/// </summary>
public sealed class ResultTableRow : Panel
{
  // The handle's line lies in the space cells leave at their end (10 px), not against the next column's text.
  private const double HandleOffset = 5;

  /// <summary>The columns' widths; <c>null</c> shows nothing yet.</summary>
  public static readonly StyledProperty<ResultTableLayout?> LayoutProperty =
    AvaloniaProperty.Register<ResultTableRow, ResultTableLayout?>(nameof(Layout));

  /// <summary>The column a child belongs to.</summary>
  public static readonly AttachedProperty<ResultTableColumn> ColumnProperty =
    AvaloniaProperty.RegisterAttached<ResultTableRow, Control, ResultTableColumn>("Column");

  static ResultTableRow()
  {
    AffectsMeasure<ResultTableRow>(LayoutProperty);
    LayoutProperty.Changed.AddClassHandler<ResultTableRow>((row, _) => row.ShowUsedCells());
  }

  /// <summary>The columns' widths; <c>null</c> shows nothing yet.</summary>
  public ResultTableLayout? Layout
  {
    get => GetValue(LayoutProperty);
    set => SetValue(LayoutProperty, value);
  }

  /// <summary>Returns the column a child belongs to.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="child"/> is null.</exception>
  public static ResultTableColumn GetColumn(Control child)
  {
    ArgumentNullException.ThrowIfNull(child);
    return child.GetValue(ColumnProperty);
  }

  /// <summary>Sets the column a child belongs to.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="child"/> is null.</exception>
  public static void SetColumn(Control child, ResultTableColumn value)
  {
    ArgumentNullException.ThrowIfNull(child);
    child.SetValue(ColumnProperty, value);
  }

  /// <summary>
  /// Returns whether dragging a column's left edge resizes it: the case right of Title, which gives or takes the space, so
  /// that the edge follows the pointer. Left of Title it is the right edge.
  /// </summary>
  /// <param name="column">The column.</param>
  public static bool ResizesAtLeftEdge(ResultTableColumn column) => column > ResultTableColumn.Title;

  /// <inheritdoc />
  protected override Size MeasureOverride(Size availableSize)
  {
    if (Layout is not { } layout)
    {
      return default;
    }

    double fixedWidth = FixedWidth(layout, availableSize.Height);
    double titleWidth = double.IsFinite(availableSize.Width)
      ? Math.Max(availableSize.Width - fixedWidth, 0)
      : layout.WidthOf(ResultTableColumn.Title);
    double height = 0;
    foreach (Control child in Children)
    {
      if (child is ColumnResizeHandle)
      {
        child.Measure(new Size(ColumnResizeHandle.HandleWidth, availableSize.Height));
        continue;
      }

      if (child.IsSet(ColumnProperty))
      {
        ResultTableColumn column = GetColumn(child);
        child.Measure(new Size(column == ResultTableColumn.Title ? titleWidth : layout.WidthOf(column), availableSize.Height));
      }

      height = Math.Max(height, child.DesiredSize.Height);
    }

    return new Size(fixedWidth + titleWidth, height);
  }

  /// <inheritdoc />
  protected override Size ArrangeOverride(Size finalSize)
  {
    if (Layout is not { } layout)
    {
      return finalSize;
    }

    double x = 0;
    foreach (Control child in Children.Where(c => !c.IsSet(ColumnProperty)))
    {
      child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
      x += child.DesiredSize.Width;
    }

    double titleWidth = Math.Max(finalSize.Width - FixedWidth(layout, finalSize.Height), 0);
    foreach (ResultTableColumn column in Enum.GetValues<ResultTableColumn>())
    {
      double width = column == ResultTableColumn.Title ? titleWidth : layout.WidthOf(column);
      foreach (Control child in Children.Where(c => c.IsVisible && c.IsSet(ColumnProperty) && GetColumn(c) == column))
      {
        double edge = ResizesAtLeftEdge(column) ? x : x + width;
        child.Arrange(child is ColumnResizeHandle
          ? new Rect(edge - HandleOffset - (ColumnResizeHandle.HandleWidth / 2), 0, ColumnResizeHandle.HandleWidth, finalSize.Height)
          : new Rect(x, 0, width, finalSize.Height));
      }

      x += width;
    }

    return finalSize;
  }

  // Everything but Title: the children without a column, then the columns.
  private double FixedWidth(ResultTableLayout layout, double height)
  {
    double width = 0;
    foreach (Control child in Children)
    {
      if (!child.IsSet(ColumnProperty))
      {
        child.Measure(new Size(double.PositiveInfinity, height));
        width += child.DesiredSize.Width;
      }
    }

    return width + Enum.GetValues<ResultTableColumn>().Where(c => c != ResultTableColumn.Title).Sum(layout.WidthOf);
  }

  // Not while measuring: a change of visibility asks for a new measure.
  private void ShowUsedCells()
  {
    foreach (Control child in Children)
    {
      if (child.IsSet(ColumnProperty))
      {
        child.SetCurrentValue(IsVisibleProperty, Layout?.Shows(GetColumn(child)) == true);
      }
    }
  }
}