using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class StatsPeriodTests
{
  private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

  [Fact]
  public void EndingToday_TimeZoneBehindUtc_EndsOnTheLocalDay()
  {
    // 22:00 on 22 December in New York.
    StatsPeriod period = StatsPeriod.EndingToday(new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero), 7, NewYork);

    Assert.Equal((new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 22)), (period.FirstDay, period.LastDay));
    Assert.Equal(new DateTime(2026, 12, 16, 5, 0, 0, DateTimeKind.Utc), period.StartUtc);
    Assert.Equal(new DateTime(2026, 12, 23, 5, 0, 0, DateTimeKind.Utc), period.EndUtc);
  }

  [Fact]
  public void EndUtc_AcrossAClockChange_DayIsTwentyThreeHours()
  {
    // Clocks in New York went forward on 8 March 2026.
    StatsPeriod period = new(new DateOnly(2026, 3, 8), 1, NewYork);

    Assert.Equal(TimeSpan.FromHours(23), period.EndUtc - period.StartUtc);
  }

  [Fact]
  public void DayOf_UtcTime_DayInTheZone()
  {
    StatsPeriod period = new(new DateOnly(2026, 12, 20), 3, NewYork);

    Assert.Equal(new DateOnly(2026, 12, 21), period.DayOf(new DateTime(2026, 12, 22, 4, 59, 0, DateTimeKind.Utc)));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(91)]
  public void Constructor_DaysOutOfRange_Throws(int days)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => new StatsPeriod(new DateOnly(2026, 12, 1), days, TimeZoneInfo.Utc));
  }
}