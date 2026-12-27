using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The movable edge of a column in the results table's header (UI-47), drawn as a thin line: a drag resizes the column
/// (<see cref="ResultTableRow.ColumnProperty"/>), and a double-click gives it its default width again. It lies above the header's
/// buttons and takes the pointer, so neither sorts.
/// </summary>
public sealed class ColumnResizeHandle : Decorator
{
  /// <summary>How wide the area is that can be grabbed.</summary>
  public const double HandleWidth = 9;

  /// <summary>The columns the handle resizes.</summary>
  public static readonly StyledProperty<ResultTableColumnsViewModel?> ColumnsProperty =
    AvaloniaProperty.Register<ColumnResizeHandle, ResultTableColumnsViewModel?>(nameof(Columns));

  // The pointer's place and the column's width when the button went down; null while nothing is dragged.
  private (double X, double Width)? _start;
  private bool _moved;

  /// <summary>Creates the handle with the resize pointer.</summary>
  public ColumnResizeHandle()
  {
    Cursor = new Cursor(StandardCursorType.SizeWestEast);
  }

  /// <summary>The columns the handle resizes.</summary>
  public ResultTableColumnsViewModel? Columns
  {
    get => GetValue(ColumnsProperty);
    set => SetValue(ColumnsProperty, value);
  }

  /// <summary>Drawn see-through, so that the whole width can be grabbed and not only the line.</summary>
  public override void Render(DrawingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
  }

  /// <inheritdoc />
  protected override void OnPointerPressed(PointerPressedEventArgs e)
  {
    ArgumentNullException.ThrowIfNull(e);
    base.OnPointerPressed(e);
    if (Columns is not { } columns || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
    {
      return;
    }

    e.Handled = true;
    ResultTableColumn column = ResultTableRow.GetColumn(this);
    if (e.ClickCount == 2)
    {
      _start = null;
      columns.ResetWidth(column);
      return;
    }

    _start = (XOf(e), columns.Layout.WidthOf(column));
    _moved = false;
    e.Pointer.Capture(this);
    columns.BeginResize(column);
  }

  /// <inheritdoc />
  protected override void OnPointerMoved(PointerEventArgs e)
  {
    ArgumentNullException.ThrowIfNull(e);
    base.OnPointerMoved(e);
    if (_start is not { } start || Columns is not { } columns)
    {
      return;
    }

    e.Handled = true;
    double moved = XOf(e) - start.X;
    if (moved == 0 && !_moved)
    {
      return;
    }

    _moved = true;
    columns.ResizeTo(start.Width + (ResultTableRow.ResizesAtLeftEdge(ResultTableRow.GetColumn(this)) ? -moved : moved));
  }

  /// <inheritdoc />
  protected override void OnPointerReleased(PointerReleasedEventArgs e)
  {
    ArgumentNullException.ThrowIfNull(e);
    base.OnPointerReleased(e);
    if (_start is not null)
    {
      e.Handled = true;
      End();
    }
  }

  /// <inheritdoc />
  protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
  {
    base.OnPointerCaptureLost(e);
    End();
  }

  private void End()
  {
    if (_start is not null)
    {
      _start = null;
      Columns?.EndResize();
    }
  }

  // In the header, which stays where it is; the handle itself moves.
  private double XOf(PointerEventArgs e) => e.GetPosition(Parent as Visual).X;
}