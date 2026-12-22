using Avalonia;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class DragPointsTests
{
  private static readonly PixelRect Screen = new(0, 0, 1920, 1040);

  [Fact]
  public void Center_Area_ReturnsItsMiddle()
  {
    Assert.Equal(new PixelPoint(150, 250), DragPoints.Center(new PixelRect(100, 200, 100, 100)));
  }

  [Fact]
  public void RightEdge_Inset_IsInsideTheRightEdgeHalfwayDown()
  {
    Assert.Equal(new PixelPoint(175, 250), DragPoints.RightEdge(new PixelRect(100, 200, 100, 100), 24));
  }

  [Fact]
  public void RightEdge_ZeroInset_IsTheLastColumn()
  {
    Assert.Equal(new PixelPoint(199, 250), DragPoints.RightEdge(new PixelRect(100, 200, 100, 100), 0));
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(100)]
  public void RightEdge_InsetOutsideTheArea_Throws(int inset)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => DragPoints.RightEdge(new PixelRect(100, 200, 100, 100), inset));
  }

  [Fact]
  public void Outside_RoomOnTheRight_IsRightOfTheWindow()
  {
    Assert.Equal(new PixelPoint(1400, 306), DragPoints.Outside(new PixelRect(40, 40, 1200, 800), Screen, 160));
  }

  [Fact]
  public void Outside_WindowAtTheRightEdge_IsLeftOfIt()
  {
    Assert.Equal(new PixelPoint(540, 306), DragPoints.Outside(new PixelRect(700, 40, 1220, 800), Screen, 160));
  }

  [Fact]
  public void Outside_WindowAsWideAsTheScreen_IsBelowIt()
  {
    Assert.Equal(new PixelPoint(960, 760), DragPoints.Outside(new PixelRect(0, 0, 1920, 600), Screen, 160));
  }

  [Fact]
  public void Outside_WindowFillsTheScreen_IsNull()
  {
    Assert.Null(DragPoints.Outside(Screen, Screen, 160));
  }

  [Fact]
  public void Outside_SecondScreenOnTheRight_UsesThatScreensCoordinates()
  {
    PixelRect second = new(1920, 0, 1920, 1080);

    Assert.Equal(new PixelPoint(3160, 306), DragPoints.Outside(new PixelRect(1960, 40, 1000, 800), second, 200));
  }

  [Fact]
  public void Outside_ZeroGap_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => DragPoints.Outside(new PixelRect(40, 40, 100, 100), Screen, 0));
  }

  [Fact]
  public void Path_FourSteps_MovesEvenlyAndEndsAtTheTarget()
  {
    Assert.Equal(
      [new PixelPoint(25, 10), new PixelPoint(50, 20), new PixelPoint(75, 30), new PixelPoint(100, 40)],
      DragPoints.Path(new PixelPoint(0, 0), new PixelPoint(100, 40), 4));
  }

  [Fact]
  public void Path_Backwards_EndsAtTheTarget()
  {
    Assert.Equal(new PixelPoint(10, 5), DragPoints.Path(new PixelPoint(300, 200), new PixelPoint(10, 5), 60)[^1]);
  }

  [Fact]
  public void Path_ZeroSteps_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => DragPoints.Path(default, new PixelPoint(1, 1), 0));
  }
}