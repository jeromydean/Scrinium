using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class StuckJobsTests
{
  private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  [Theory]
  [InlineData(1, false)]
  [InlineData(2, true)]
  public void IsStuck_LeaseLosses_AtTheThreshold(int losses, bool expected)
  {
    Assert.Equal(expected, StuckJobs.IsStuck(losses, null, new HealthThresholds(), Now));
  }

  [Theory]
  [InlineData(15 * 60, false)]
  [InlineData(15 * 60 + 1, true)]
  public void IsStuck_Waiting_JustPastTheThreshold(int waitedSeconds, bool expected)
  {
    Assert.Equal(expected, StuckJobs.IsStuck(0, Now.AddSeconds(-waitedSeconds), new HealthThresholds(), Now));
  }

  [Fact]
  public void IsStuck_NullThresholds_Throws()
  {
    // The null is the case under test.
    Assert.Throws<ArgumentNullException>(() => StuckJobs.IsStuck(0, null, null!, Now));
  }
}