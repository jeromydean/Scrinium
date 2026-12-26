using Scrinium.Desktop.Views.Home;

namespace Scrinium.Desktop.Tests;

public sealed class ChartScaleTests
{
  [Theory]
  [InlineData(0, 1, 1)]
  [InlineData(1, 1, 1)]
  [InlineData(3, 1, 3)]
  [InlineData(4, 2, 4)]
  [InlineData(61, 50, 100)]
  [InlineData(1480, 500, 1500)]
  [InlineData(1501, 1000, 2000)]
  public void For_Highest_HasRoundStepsAndAtMostFourLines(long highest, long step, long top)
  {
    ChartScale scale = ChartScale.For(highest);

    Assert.Equal(new ChartScale(step, top), scale);
    Assert.InRange(scale.Lines().Count, 2, 4);
    Assert.Equal(0, scale.Lines()[0]);
    Assert.Equal(top, scale.Lines()[^1]);
  }

  [Fact]
  public void For_Negative_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => ChartScale.For(-1));
}