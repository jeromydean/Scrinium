using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views;

public sealed class ResultsWidthClassesTests
{
  [Theory]
  [InlineData(0, "")]
  [InlineData(691, "")]
  [InlineData(690, "max690")]
  [InlineData(480.5, "max690")]
  [InlineData(480, "max690 max480")]
  public void For_Width_ReturnsEveryLimitItIsWithin(double width, string expected)
  {
    Assert.Equal(expected, string.Join(' ', ResultsWidthClasses.For(width)));
  }

  [AvaloniaFact]
  public void Apply_WiderAgain_TakesTheClassesAwayAndKeepsOthers()
  {
    Panel column = new();
    column.Classes.Add("own");

    ResultsWidthClasses.Apply(column, 480);
    Assert.Equal(["own", "max690", "max480"], column.Classes);

    ResultsWidthClasses.Apply(column, 800);
    Assert.Equal(["own"], column.Classes);
  }

  [AvaloniaFact]
  public void Apply_NoColumn_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => ResultsWidthClasses.Apply(null!, 800)); // Null on purpose: the guard is tested.
  }
}