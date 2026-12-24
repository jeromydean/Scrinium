using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class UploadHistogramSpanTests
{
  // A Wednesday.
  private static readonly DateOnly Today = new(2026, 12, 23);

  [Fact]
  public void For_NothingGiven_TheLast30DaysByDay()
  {
    UploadHistogramSpan span = UploadHistogramSpan.For(null, null, Today);

    Assert.Equal(new UploadHistogramSpan(new DateOnly(2026, 11, 24), Today, HistogramInterval.Day), span);
  }

  [Theory]
  [InlineData(62, HistogramInterval.Day)]
  [InlineData(63, HistogramInterval.Week)]
  [InlineData(366, HistogramInterval.Week)]
  [InlineData(367, HistogramInterval.Month)]
  public void For_SpanLength_PicksTheInterval(int days, HistogramInterval expected)
  {
    DateOnly from = Today.AddDays(-(days - 1));

    UploadHistogramSpan span = UploadHistogramSpan.For(from, Today, Today);

    Assert.Equal(expected, span.Interval);
  }

  [Fact]
  public void For_OnlyFrom_EndsToday()
  {
    UploadHistogramSpan span = UploadHistogramSpan.For(new DateOnly(2026, 12, 1), null, Today);

    Assert.Equal(new UploadHistogramSpan(new DateOnly(2026, 12, 1), Today, HistogramInterval.Day), span);
  }

  [Fact]
  public void For_OnlyFromAfterToday_EndsOnFrom()
  {
    DateOnly from = Today.AddDays(5);

    UploadHistogramSpan span = UploadHistogramSpan.For(from, null, Today);

    Assert.Equal(new UploadHistogramSpan(from, from, HistogramInterval.Day), span);
  }

  [Fact]
  public void For_OnlyTo_The30DaysEndingThen()
  {
    UploadHistogramSpan span = UploadHistogramSpan.For(null, new DateOnly(2026, 6, 30), Today);

    Assert.Equal(new UploadHistogramSpan(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), HistogramInterval.Day), span);
  }

  [Fact]
  public void For_WeekSpan_WidensToMondayAndSunday()
  {
    // Thursday 1 Oct 2026 to Wednesday 23 Dec 2026: 84 days.
    UploadHistogramSpan span = UploadHistogramSpan.For(new DateOnly(2026, 10, 1), Today, Today);

    Assert.Equal(new UploadHistogramSpan(new DateOnly(2026, 9, 28), new DateOnly(2026, 12, 27), HistogramInterval.Week), span);
    Assert.Equal(DayOfWeek.Monday, span.From.DayOfWeek);
    Assert.Equal(DayOfWeek.Sunday, span.To.DayOfWeek);
  }

  [Fact]
  public void For_MonthSpan_WidensToWholeMonths()
  {
    UploadHistogramSpan span = UploadHistogramSpan.For(new DateOnly(2024, 2, 10), new DateOnly(2026, 2, 3), Today);

    Assert.Equal(new UploadHistogramSpan(new DateOnly(2024, 2, 1), new DateOnly(2026, 2, 28), HistogramInterval.Month), span);
  }

  [Fact]
  public void For_FromAfterTo_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => UploadHistogramSpan.For(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1), Today));
  }

  [Fact]
  public void For_SameDay_OneDayByDay()
  {
    UploadHistogramSpan span = UploadHistogramSpan.For(Today, Today, Today);

    Assert.Equal(new UploadHistogramSpan(Today, Today, HistogramInterval.Day), span);
  }
}