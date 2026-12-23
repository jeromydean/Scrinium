using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class PercentilesTests
{
  private static readonly double[] Values = [10, 20, 30, 40];

  [Theory]
  [InlineData(0, 10)]
  [InlineData(0.5, 25)]
  [InlineData(0.95, 38.5)]
  [InlineData(1, 40)]
  public void Continuous_Fraction_InterpolatesLikePostgres(double fraction, double expected)
  {
    Assert.Equal(expected, Percentiles.Continuous(Values, fraction), 6);
  }

  [Fact]
  public void Continuous_OneValue_ThatValue()
  {
    Assert.Equal(7, Percentiles.Continuous([7.0], 0.95));
  }

  [Fact]
  public void Continuous_Empty_Throws()
  {
    Assert.Throws<ArgumentException>(() => Percentiles.Continuous([], 0.5));
  }

  [Theory]
  [InlineData(-0.1)]
  [InlineData(1.1)]
  public void Continuous_FractionOutOfRange_Throws(double fraction)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Percentiles.Continuous(Values, fraction));
  }
}