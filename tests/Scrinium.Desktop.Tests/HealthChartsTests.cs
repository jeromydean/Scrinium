using Scrinium.Desktop.Views.Settings;

namespace Scrinium.Desktop.Tests;

public sealed class HealthChartsTests
{
  [Theory]
  [InlineData(new int[0], 5.0)]
  [InlineData(new[] { 0, 0 }, 5.0)]
  [InlineData(new[] { 1, 4 }, 5.0)]
  public void CountTop_OnlySmallCounts_KeepsAScaleUpToFive(int[] values, double expected)
  {
    Assert.Equal(expected, HealthCharts.CountTop(values));
  }

  [Theory]
  [InlineData(new[] { 5 })]
  [InlineData(new[] { 0, 120 })]
  public void CountTop_LargerCounts_LeavesTheTopToTheChart(int[] values)
  {
    Assert.Null(HealthCharts.CountTop(values));
  }

  [Theory]
  [InlineData(new double[0], 10.0)]
  [InlineData(new[] { 9.9 }, 10.0)]
  [InlineData(new[] { 10.0 }, null)]
  [InlineData(new[] { 0.5, 250 }, null)]
  public void AxisTop_Values_FixedOnlyBelowTheSmallest(double[] values, double? expected)
  {
    Assert.Equal(expected, HealthCharts.AxisTop(values, HealthCharts.SmallestTimeTop));
  }

  [Fact]
  public void CountTop_Null_Throws()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => HealthCharts.CountTop(null!));
  }
}