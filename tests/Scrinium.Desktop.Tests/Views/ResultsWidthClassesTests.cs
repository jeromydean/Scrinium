using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views;

public sealed class ResultsWidthClassesTests
{
  [Theory]
  [InlineData(0, "")]
  [InlineData(1281, "")]
  [InlineData(1280, "max1280")]
  [InlineData(1030.5, "max1280 max1130")]
  [InlineData(801, "max1280 max1130 max1030 max900 max805")]
  [InlineData(800, "max1280 max1130 max1030 max900 max805 max800")]
  [InlineData(480, "max1280 max1130 max1030 max900 max805 max800 max690 max665 max650 max480")]
  public void For_Width_ReturnsEveryLimitItIsWithin(double width, string expected)
  {
    Assert.Equal(expected, string.Join(' ', ResultsWidthClasses.For(width)));
  }

  [AvaloniaFact]
  public void Apply_WiderAgain_TakesTheClassesAwayAndKeepsOthers()
  {
    Panel column = new();
    column.Classes.Add("own");

    ResultsWidthClasses.Apply(column, 1100);
    Assert.Equal(["own", "max1280", "max1130"], column.Classes);

    ResultsWidthClasses.Apply(column, 1300);
    Assert.Equal(["own"], column.Classes);
  }

  [AvaloniaFact]
  public void Apply_NoColumn_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => ResultsWidthClasses.Apply(null!, 800)); // Null on purpose: the guard is tested.
  }
}