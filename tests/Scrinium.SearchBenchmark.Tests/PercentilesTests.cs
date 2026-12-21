using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class PercentilesTests
{
  [Fact]
  public void NearestRank_NoValues_IsNull()
  {
    Assert.Null(Percentiles.NearestRank([], 50));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(50)]
  [InlineData(100)]
  public void NearestRank_OneValue_IsThatValue(double percent)
  {
    Assert.Equal(7.0, Percentiles.NearestRank([7.0], percent));
  }

  [Theory]
  [InlineData(50, 50)]
  [InlineData(95, 95)]
  [InlineData(99, 99)]
  [InlineData(100, 100)]
  [InlineData(0, 1)]
  public void NearestRank_OneToHundred_GivesTheRank(double percent, double expected)
  {
    double[] values = Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToArray();

    Assert.Equal(expected, Percentiles.NearestRank(values, percent));
  }

  [Fact]
  public void NearestRank_PercentOutOfRange_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Percentiles.NearestRank([1.0], 101));
  }

  [Fact]
  public void LatencySummary_Empty_HasNoPercentiles()
  {
    LatencySummary summary = LatencySummary.From([]);

    Assert.Equal(new LatencySummary(0, null, null, null), summary);
  }
}