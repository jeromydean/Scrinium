using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed class SidePanelTests
{
  [Theory]
  [InlineData(380, 1000, 380)]
  [InlineData(380, 420, 380)]
  [InlineData(380, 400, 360)]
  [InlineData(132, 40, 0)]
  [InlineData(132, 0, 0)]
  public void FlyoutWidth_AreaWidth_IsThePanelsOwnButLeaves40Free(double width, double areaWidth, double expected)
  {
    Assert.Equal(expected, SidePanel.FlyoutWidth(width, areaWidth));
  }
}