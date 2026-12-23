using Scrinium.Core.Uploads;

namespace Scrinium.Core.Tests;

public class IndexStatusTests
{
  private static readonly DateTime Finished = new(2026, 12, 22, 14, 0, 0, DateTimeKind.Utc);

  [Fact]
  public void IsIndexed_NothingPending_ReturnsTrue()
  {
    Assert.True(new IndexStatus(0, 0, null).IsIndexed(Finished));
  }

  [Fact]
  public void IsIndexed_OldestPendingIsNewer_ReturnsTrue()
  {
    Assert.True(new IndexStatus(3, 0, Finished.AddTicks(1)).IsIndexed(Finished));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void IsIndexed_PendingAtOrBeforeTheFinish_ReturnsFalse(int offsetSeconds)
  {
    Assert.False(new IndexStatus(1, 0, Finished.AddSeconds(offsetSeconds)).IsIndexed(Finished));
  }

  [Fact]
  public void IsIndexed_OnlyDeadChanges_ReturnsTrue()
  {
    Assert.True(new IndexStatus(0, 4, null).IsIndexed(Finished));
  }

  [Theory]
  [InlineData(0, true)]
  [InlineData(1, false)]
  public void UpToDate_FollowsThePendingCount(int pending, bool expected)
  {
    Assert.Equal(expected, new IndexStatus(pending, 2, pending == 0 ? null : Finished).UpToDate);
  }
}