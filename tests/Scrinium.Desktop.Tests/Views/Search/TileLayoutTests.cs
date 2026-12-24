using Avalonia;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views.Search;

public sealed class TileLayoutTests
{
  // 176 px tiles, 12 px apart: a row pitch of 280.
  private static TileLayout Layout(double width) => new(width, 176, 268, 12);

  [Theory]
  [InlineData(1000, 5)]
  [InlineData(928, 5)]
  [InlineData(927, 4)]
  [InlineData(176, 1)]
  [InlineData(100, 1)]
  [InlineData(0, 1)]
  [InlineData(double.PositiveInfinity, 1)]
  public void Columns_Width_FitsWholeTilesAndAtLeastOne(double width, int expected)
  {
    Assert.Equal(expected, Layout(width).Columns);
  }

  [Fact]
  public void Bounds_Index_PlacesTilesInLeftAlignedRows()
  {
    TileLayout layout = Layout(1000);

    Assert.Equal(new Rect(0, 0, 176, 268), layout.Bounds(0));
    Assert.Equal(new Rect(188, 0, 176, 268), layout.Bounds(1));
    Assert.Equal(new Rect(752, 0, 176, 268), layout.Bounds(4));
    Assert.Equal(new Rect(0, 280, 176, 268), layout.Bounds(5));
    Assert.Equal(new Rect(376, 560, 176, 268), layout.Bounds(12));
  }

  [Theory]
  [InlineData(0, 0, 0)]
  [InlineData(1, 1, 268)]
  [InlineData(5, 1, 268)]
  [InlineData(6, 2, 548)]
  [InlineData(200, 40, 11188)]
  public void RowsAndExtentHeight_Count_CoverEveryTileWithoutATrailingGap(int count, int rows, double height)
  {
    TileLayout layout = Layout(1000);

    Assert.Equal(rows, layout.Rows(count));
    Assert.Equal(height, layout.ExtentHeight(count));
  }

  [Theory]
  [InlineData(600, 2)]
  [InlineData(548, 2)]
  [InlineData(547, 1)]
  [InlineData(100, 1)]
  [InlineData(0, 1)]
  [InlineData(double.NaN, 1)]
  public void RowsPerPage_ViewportHeight_CountsWholeRowsAndAtLeastOne(double height, int expected)
  {
    Assert.Equal(expected, Layout(1000).RowsPerPage(height));
  }

  [Theory]
  // At the top, 600 px touches rows 0 to 2; one more row after.
  [InlineData(0, 600, 200, 0, 20)]
  // Scrolled to row 10: rows 10 to 12 touched, plus row 9 before and row 13 after.
  [InlineData(2800, 600, 200, 45, 70)]
  // A viewport ending exactly where row 3 starts doesn't touch row 3.
  [InlineData(0, 840, 200, 0, 20)]
  // Near the end, the range stops at the last tile.
  [InlineData(10800, 600, 200, 185, 200)]
  // Fewer tiles than the viewport holds.
  [InlineData(0, 600, 7, 0, 7)]
  // A viewport above the grid (the list's padding) starts at the first row.
  [InlineData(-12, 600, 200, 0, 20)]
  // A viewport past the end keeps the last row.
  [InlineData(50000, 600, 200, 195, 200)]
  // No height: the row at the top, with one row before and one after.
  [InlineData(2800, 0, 200, 45, 60)]
  [InlineData(0, 600, 0, 0, 0)]
  public void RealizedRange_Viewport_IsTheTouchedRowsPlusOneEachSide(double top, double height, int count, int start, int end)
  {
    Assert.Equal((start, end), Layout(1000).RealizedRange(top, height, count));
  }

  [Theory]
  [InlineData(7, TileMove.Left, 6)]
  [InlineData(5, TileMove.Left, 5)]
  [InlineData(7, TileMove.Right, 8)]
  [InlineData(9, TileMove.Right, 9)]
  [InlineData(7, TileMove.Up, 2)]
  [InlineData(2, TileMove.Up, 2)]
  [InlineData(2, TileMove.Down, 7)]
  [InlineData(7, TileMove.Home, 0)]
  [InlineData(7, TileMove.End, 22)]
  [InlineData(17, TileMove.PageUp, 7)]
  [InlineData(7, TileMove.PageUp, 2)]
  [InlineData(2, TileMove.PageDown, 12)]
  [InlineData(17, TileMove.PageDown, 22)]
  public void Move_Key_MovesByTileRowOrPage(int index, TileMove move, int expected)
  {
    // 23 tiles in 5 columns: the last row holds 20, 21 and 22. A page is two rows.
    Assert.Equal(expected, Layout(1000).Move(index, move, 23, 2));
  }

  [Theory]
  [InlineData(19, 22)]
  [InlineData(16, 21)]
  [InlineData(22, 22)]
  [InlineData(21, 21)]
  public void Move_DownIntoAShorterLastRow_GoesToItsLastTileOrStays(int index, int expected)
  {
    Assert.Equal(expected, Layout(1000).Move(index, TileMove.Down, 23, 2));
  }

  [Theory]
  [InlineData(TileMove.Right, 0)]
  [InlineData(TileMove.Down, 0)]
  [InlineData(TileMove.End, 22)]
  public void Move_FromNoTile_GoesToTheFirstOrForEndTheLast(TileMove move, int expected)
  {
    Assert.Equal(expected, Layout(1000).Move(-1, move, 23, 2));
  }

  [Fact]
  public void Move_NoTiles_ReturnsMinusOne()
  {
    Assert.Equal(-1, Layout(1000).Move(0, TileMove.Down, 0, 2));
  }

  [Fact]
  public void Move_UnknownKey_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Layout(1000).Move(0, (TileMove)99, 23, 2));
  }
}