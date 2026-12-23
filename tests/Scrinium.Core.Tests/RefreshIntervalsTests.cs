using Scrinium.Core.Search;

namespace Scrinium.Core.Tests;

public sealed class RefreshIntervalsTests
{
  [Theory]
  [InlineData("1s", true)]
  [InlineData("500ms", true)]
  [InlineData("2m", true)]
  [InlineData("-1", true)]
  [InlineData("0s", false)]
  [InlineData("1h", false)]
  [InlineData("1 s", false)]
  [InlineData("s", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void IsValid_Value_AcceptsOnlyWhatOpenSearchTakes(string? value, bool expected)
  {
    Assert.Equal(expected, RefreshIntervals.IsValid(value));
  }
}