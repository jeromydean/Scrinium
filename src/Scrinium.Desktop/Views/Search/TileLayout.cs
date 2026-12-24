using Avalonia;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The arithmetic of the results grid (UI-30, <see cref="VirtualizingTilePanel"/>): tiles of one size in rows,
/// left-aligned, with <see cref="Spacing"/> between them. Pure, so it is tested without a window.
/// </summary>
/// <param name="Width">The width the tiles are laid out in.</param>
/// <param name="ItemWidth">One tile's width.</param>
/// <param name="ItemHeight">One tile's height.</param>
/// <param name="Spacing">The gap between tiles, across and down.</param>
public sealed record TileLayout(double Width, double ItemWidth, double ItemHeight, double Spacing)
{
  /// <summary>How many tiles fit in a row: at least one.</summary>
  public int Columns =>
    double.IsFinite(Width) && Width > 0
      ? Math.Max(1, (int)Math.Floor((Width + Spacing) / (ItemWidth + Spacing)))
      : 1;

  /// <summary>The distance from one row's top to the next.</summary>
  public double RowPitch => ItemHeight + Spacing;

  /// <summary>The row of a tile, from 0.</summary>
  public int RowOf(int index) => index / Columns;

  /// <summary>The column of a tile, from 0.</summary>
  public int ColumnOf(int index) => index % Columns;

  /// <summary>Where a tile goes.</summary>
  public Rect Bounds(int index) =>
    new(ColumnOf(index) * (ItemWidth + Spacing), RowOf(index) * RowPitch, ItemWidth, ItemHeight);

  /// <summary>How many rows <paramref name="count"/> tiles take.</summary>
  public int Rows(int count) => count <= 0 ? 0 : ((count - 1) / Columns) + 1;

  /// <summary>The height of all rows of <paramref name="count"/> tiles; 0 for none.</summary>
  public double ExtentHeight(int count)
  {
    int rows = Rows(count);
    return rows == 0 ? 0 : (rows * ItemHeight) + ((rows - 1) * Spacing);
  }

  /// <summary>How many whole rows fit in a viewport this tall: at least one.</summary>
  public int RowsPerPage(double viewportHeight) =>
    double.IsFinite(viewportHeight) && viewportHeight > 0
      ? Math.Max(1, (int)Math.Floor((viewportHeight + Spacing) / RowPitch))
      : 1;

  /// <summary>
  /// The tiles to realize for a viewport: every row it touches plus one row before and one after, as
  /// <c>[Start, End)</c> indexes. Empty for no tiles.
  /// </summary>
  /// <param name="top">The viewport's top, from the grid's top.</param>
  /// <param name="height">The viewport's height.</param>
  /// <param name="count">How many tiles there are.</param>
  public (int Start, int End) RealizedRange(double top, double height, int count)
  {
    if (count <= 0)
    {
      return (0, 0);
    }

    double from = Math.Max(0, top);
    double to = Math.Max(from, top + Math.Max(0, height));
    int firstRow = (int)Math.Floor(from / RowPitch) - 1;
    int lastRow = (to <= from ? firstRow + 1 : (int)Math.Ceiling(to / RowPitch) - 1) + 1;
    int lastTileRow = Rows(count) - 1;
    firstRow = Math.Clamp(firstRow, 0, lastTileRow);
    lastRow = Math.Clamp(lastRow, firstRow, lastTileRow);
    return (firstRow * Columns, Math.Min(count, (lastRow + 1) * Columns));
  }

  /// <summary>
  /// The tile a key moves the selection to, or -1 when there are no tiles. From no tile (-1) every key goes to the
  /// first tile, End to the last. Left and Right stay within the row; Up and Down keep the column, and Down into a
  /// shorter last row goes to its last tile; the edges stop the move.
  /// </summary>
  /// <param name="index">The current tile, or -1.</param>
  /// <param name="move">The key.</param>
  /// <param name="count">How many tiles there are.</param>
  /// <param name="rowsPerPage">How many rows PageUp and PageDown move (<see cref="RowsPerPage"/>).</param>
  public int Move(int index, TileMove move, int count, int rowsPerPage)
  {
    if (count <= 0)
    {
      return -1;
    }

    int last = count - 1;
    if (index < 0 || index > last)
    {
      return move == TileMove.End ? last : 0;
    }

    int columns = Columns;
    int step = columns * Math.Max(1, rowsPerPage);
    return move switch
    {
      TileMove.Left => ColumnOf(index) == 0 ? index : index - 1,
      TileMove.Right => ColumnOf(index) == columns - 1 || index == last ? index : index + 1,
      TileMove.Up => index - columns >= 0 ? index - columns : index,
      TileMove.Down => Down(index, columns, last),
      TileMove.Home => 0,
      TileMove.End => last,
      TileMove.PageUp => index - step >= 0 ? index - step : ColumnOf(index),
      TileMove.PageDown => Math.Min(index + step, last),
      _ => throw new ArgumentOutOfRangeException(nameof(move), move, "Unknown move."),
    };
  }

  private int Down(int index, int columns, int last)
  {
    if (index + columns <= last)
    {
      return index + columns;
    }

    // The next row is shorter: its last tile, if there is a next row at all.
    return RowOf(last) > RowOf(index) ? last : index;
  }
}