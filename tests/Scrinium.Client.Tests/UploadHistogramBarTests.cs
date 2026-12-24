using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class UploadHistogramBarTests
{
  [Fact]
  public void Range_Day_IsThatDay()
  {
    Assert.Equal((new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 18)), UploadHistogramBar.Range(new DateOnly(2026, 12, 18), HistogramPeriod.Day));
  }

  [Fact]
  public void Range_MondayWeek_MondayToSunday()
  {
    Assert.Equal((new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 20)), UploadHistogramBar.Range(new DateOnly(2026, 12, 14), HistogramPeriod.Week));
  }

  [Theory]
  [InlineData(2026, 12, 31)]
  [InlineData(2026, 2, 28)]
  [InlineData(2028, 2, 29)]
  [InlineData(2026, 4, 30)]
  public void Range_Month_FirstToLastDayOfTheMonth(int year, int month, int lastDay)
  {
    Assert.Equal((new DateOnly(year, month, 1), new DateOnly(year, month, lastDay)), UploadHistogramBar.Range(new DateOnly(year, month, 1), HistogramPeriod.Month));
  }

  [Fact]
  public void Range_UnknownPeriod_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => UploadHistogramBar.Range(new DateOnly(2026, 1, 1), (HistogramPeriod)9));
  }

  [Theory]
  [InlineData(HistogramPeriod.Day, 34, "18 Dec 2026: 34 documents")]
  [InlineData(HistogramPeriod.Week, 1, "Week of 18 Dec 2026: 1 document")]
  [InlineData(HistogramPeriod.Month, 0, "Dec 2026: 0 documents")]
  public void ToolTip_Period_NamesThePeriodAndTheCount(HistogramPeriod period, long count, string expected)
  {
    Assert.Equal(expected, new UploadHistogramBar(new DateOnly(2026, 12, 18), count, period).ToolTip);
  }

  [Theory]
  [InlineData("day", HistogramPeriod.Day)]
  [InlineData("week", HistogramPeriod.Week)]
  [InlineData("month", HistogramPeriod.Month)]
  [InlineData("year", null)]
  [InlineData(null, null)]
  public void ParsePeriod_ApiInterval_ReadsDayWeekMonthOnly(string? interval, HistogramPeriod? expected)
  {
    Assert.Equal(expected, UploadHistogramBar.ParsePeriod(interval));
  }

  [Fact]
  public void From_Histogram_OneBarPerBucket()
  {
    FacetHistogram histogram = new("week", "Europe/Berlin", [new FacetHistogramBucket(new DateOnly(2026, 12, 7), 3), new FacetHistogramBucket(new DateOnly(2026, 12, 14), 0)]);

    IReadOnlyList<UploadHistogramBar> bars = UploadHistogramBar.From(histogram);

    Assert.Equal([new UploadHistogramBar(new DateOnly(2026, 12, 7), 3, HistogramPeriod.Week), new UploadHistogramBar(new DateOnly(2026, 12, 14), 0, HistogramPeriod.Week)], bars);
  }

  [Fact]
  public void From_UnknownInterval_NoBars()
  {
    Assert.Empty(UploadHistogramBar.From(new FacetHistogram("hour", "UTC", [new FacetHistogramBucket(new DateOnly(2026, 12, 7), 3)])));
  }

  [Fact]
  public void Describe_Days_SpanAndBusiestDay()
  {
    List<UploadHistogramBar> bars = Enumerable.Range(1, 30).Select(d => new UploadHistogramBar(new DateOnly(2026, 12, d), d == 18 ? 52 : 1, HistogramPeriod.Day)).ToList();

    Assert.Equal("Uploads per day, 1 Dec to 30 Dec 2026; most on 18 Dec, 52", UploadHistogramBar.Describe(bars));
  }

  [Fact]
  public void Describe_AllZero_SaysNone()
  {
    UploadHistogramBar[] bars = [new(new DateOnly(2025, 12, 1), 0, HistogramPeriod.Month), new(new DateOnly(2026, 1, 1), 0, HistogramPeriod.Month)];

    Assert.Equal("Uploads per month, 1 Dec 2025 to 31 Jan 2026; none", UploadHistogramBar.Describe(bars));
  }

  [Fact]
  public void Describe_NoBars_Empty()
  {
    Assert.Equal(string.Empty, UploadHistogramBar.Describe([]));
  }
}