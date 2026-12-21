using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class IngestionRetryTests
{
  [Theory]
  [InlineData(1, 10)]
  [InlineData(2, 20)]
  [InlineData(3, 40)]
  [InlineData(5, 160)]
  [InlineData(6, 300)]
  [InlineData(1000, 300)]
  public void DelayAfter_FailedAttempts_DoublesFromTenSecondsUpToFiveMinutes(int failedAttempts, int expectedSeconds)
  {
    Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), IngestionRetry.DelayAfter(failedAttempts));
  }

  [Fact]
  public void DelayAfter_NoFailure_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => IngestionRetry.DelayAfter(0));
  }

  [Theory]
  [InlineData(4, false)]
  [InlineData(5, true)]
  [InlineData(6, true)]
  public void IsExhausted_FailedAttempts_IsTrueFromTheMaximum(int failedAttempts, bool expected)
  {
    Assert.Equal(expected, IngestionRetry.IsExhausted(failedAttempts));
  }
}