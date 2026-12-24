using Scrinium.DocumentGenerator.Load;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SearchLoadPlanTests
{
  [Theory]
  [InlineData(0, 0)]
  [InlineData(0.999, 0)]
  [InlineData(1, 1)]
  [InlineData(30, 30)]
  [InlineData(60, 60)]
  public void DueBy_Steady_GrowsEvenly(double seconds, long expected)
  {
    SearchLoadPlan plan = new(60, SearchLoadPattern.Steady, 8);

    Assert.Equal(expected, plan.DueBy(TimeSpan.FromSeconds(seconds)));
    Assert.Equal(60, plan.RateAt(TimeSpan.FromSeconds(seconds)));
  }

  [Theory]
  [InlineData(0, 100)]
  [InlineData(75, 180)]
  [InlineData(150, 100)]
  [InlineData(225, 20)]
  public void RateAt_Wave_SwingsBetweenAFifthAndNineFifths(int seconds, double expected)
  {
    Assert.Equal(expected, new SearchLoadPlan(100, SearchLoadPattern.Wave, 8).RateAt(TimeSpan.FromSeconds(seconds)), 6);
  }

  [Theory]
  [InlineData(60)]
  [InlineData(7)]
  [InlineData(6000)]
  public void DueBy_WaveOverAWholePeriod_IsTheRateTimesFiveMinutes(int rate)
  {
    Assert.Equal(rate * 5, new SearchLoadPlan(rate, SearchLoadPattern.Wave, 8).DueBy(SearchLoadPlan.WavePeriod));
  }

  [Fact]
  public void DueBy_Wave_NeverShrinks()
  {
    SearchLoadPlan plan = new(60, SearchLoadPattern.Wave, 8);

    long[] due = [.. Enumerable.Range(0, 601).Select(s => plan.DueBy(TimeSpan.FromSeconds(s)))];

    Assert.Equal(due.Order(), due);
  }

  [Theory]
  [InlineData(0, 8)]
  [InlineData(60, 0)]
  public void Constructor_OutOfRange_Throws(double rate, int maxInFlight)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => new SearchLoadPlan(rate, SearchLoadPattern.Steady, maxInFlight));
  }
}