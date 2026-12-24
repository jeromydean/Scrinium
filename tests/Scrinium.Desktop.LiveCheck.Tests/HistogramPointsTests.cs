using Avalonia;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class HistogramPointsTests
{
  private static readonly DateOnly First = new(2026, 12, 1);

  private static List<UploadHistogramBar> Days(int count) =>
    Enumerable.Range(0, count).Select(i => new UploadHistogramBar(First.AddDays(i), i, HistogramPeriod.Day)).ToList();

  [Fact]
  public void IndexOf_LastDay_ReturnsTheLastBar()
  {
    Assert.Equal(29, HistogramPoints.IndexOf(Days(30), First.AddDays(29)));
  }

  [Fact]
  public void IndexOf_DayInsideAWeek_ReturnsThatWeek()
  {
    List<UploadHistogramBar> weeks = [new(new DateOnly(2026, 11, 30), 1, HistogramPeriod.Week), new(new DateOnly(2026, 12, 7), 1, HistogramPeriod.Week)];

    Assert.Equal(1, HistogramPoints.IndexOf(weeks, new DateOnly(2026, 12, 10)));
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(30)]
  public void IndexOf_DayOutsideTheBars_ReturnsMinusOne(int offset)
  {
    Assert.Equal(-1, HistogramPoints.IndexOf(Days(30), First.AddDays(offset)));
  }

  [Fact]
  public void IndexOf_NoBars_ReturnsMinusOne()
  {
    Assert.Equal(-1, HistogramPoints.IndexOf([], First));
  }

  [Fact]
  public void IndexOf_Null_ThrowsArgumentNullException()
  {
    // null! on purpose: the test checks the guard against a caller without nullable checks.
    Assert.Throws<ArgumentNullException>(() => HistogramPoints.IndexOf(null!, First));
  }

  [Theory]
  [InlineData(0, 5)]
  [InlineData(29, 295)]
  public void ColumnPoint_Column_IsItsMiddleNearTheBottom(int index, double x)
  {
    Assert.Equal(new Point(x, 56), HistogramPoints.ColumnPoint(new Size(300, 60), index, 30));
  }

  [Theory]
  [InlineData(-1, 30)]
  [InlineData(30, 30)]
  [InlineData(0, 0)]
  public void ColumnPoint_IndexOutsideTheColumns_Throws(int index, int count)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => HistogramPoints.ColumnPoint(new Size(300, 60), index, count));
  }

  [Fact]
  public void ColumnPoint_ChartTooLow_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => HistogramPoints.ColumnPoint(new Size(300, HistogramPoints.BottomInset), 0, 30));
  }
}