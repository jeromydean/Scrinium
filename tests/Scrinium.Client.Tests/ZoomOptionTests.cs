using Scrinium.Client.Viewing;

namespace Scrinium.Client.Tests;

// PREF-1: the zoom a document opened next starts at.
public sealed class ZoomOptionTests
{
  [Fact]
  public void For_FitWidth_IsFitWidth()
  {
    Assert.Same(ZoomOption.FitWidth, ZoomOption.For(ViewerZoom.FitWidth));
  }

  [Fact]
  public void For_FitPage_IsFitPage()
  {
    Assert.Same(ZoomOption.FitPage, ZoomOption.For(ViewerZoom.FitPage));
  }

  [Fact]
  public void For_ActualSize_IsTheHundredPercentEntryOfAll()
  {
    ZoomOption zoom = ZoomOption.For(ViewerZoom.ActualSize);

    Assert.Same(ZoomOption.ActualSize, zoom);
    Assert.Equal((ZoomFit.None, 100, "100%"), (zoom.Fit, zoom.Percent, zoom.Label));
    Assert.Contains(zoom, ZoomOption.All);
  }

  [Fact]
  public void For_UndefinedValue_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ZoomOption.For((ViewerZoom)42));
  }
}