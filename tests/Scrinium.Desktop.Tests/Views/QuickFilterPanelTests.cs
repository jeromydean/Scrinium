using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views;

public sealed class QuickFilterPanelTests
{
  // Three buttons of 100 and a tail of 80, with a gap of 6 after each button.
  [Theory]
  [InlineData(1000, 3)]
  [InlineData(398, 3)]
  [InlineData(397, 2)]
  [InlineData(292, 2)]
  [InlineData(100, 0)]
  [InlineData(0, 0)]
  public void CountFitting_Width_KeepsRoomForTheLastButtons(double width, int expected)
  {
    Assert.Equal(expected, QuickFilterPanel.CountFitting([100, 100, 100], 80, width));
  }
}