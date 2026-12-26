using Scrinium.Client.Api;
using Scrinium.Client.Home;

namespace Scrinium.Client.Tests.Home;

public sealed class WeeklyTypeChartTests
{
  // A Friday; its week starts on Monday 21 Dec 2026.
  private static readonly DateOnly Today = new(2026, 12, 25);
  private static readonly DateOnly Monday = new(2026, 12, 21);
  private static readonly Guid A = Guid.Parse("0198a3b4-0000-7000-8000-00000000000a");
  private static readonly Guid B = Guid.Parse("0198a3b4-0000-7000-8000-00000000000b");
  private static readonly Guid C = Guid.Parse("0198a3b4-0000-7000-8000-00000000000c");
  private static readonly Guid D = Guid.Parse("0198a3b4-0000-7000-8000-00000000000d");
  private static readonly Guid E = Guid.Parse("0198a3b4-0000-7000-8000-00000000000e");

  private static FacetHistogram Weeks(params (int WeeksAgo, long Count)[] counts) =>
    new("week", "UTC", counts.Select(c => new FacetHistogramBucket(Monday.AddDays(-7 * c.WeeksAgo), c.Count)).ToList());

  private static string NameOf(Guid id) => id.ToString()[^1..];

  [Theory]
  [InlineData("2026-12-21", "2026-12-21")]
  [InlineData("2026-12-27", "2026-12-21")]
  [InlineData("2027-01-01", "2026-12-28")]
  public void StartOfWeek_AnyDay_IsItsMonday(string day, string expected) =>
    Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), WeeklyTypeChart.StartOfWeek(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));

  [Fact]
  public void TopTypes_MoreThanFour_TakesTheMostCommonAndTiesByName()
  {
    FacetDocumentType[] counts = [new(E, 5), new(D, 5), new(C, 5), new(B, 9), new(A, 5), new(null, 100)];

    Assert.Equal([B, A, C, D], WeeklyTypeChart.TopTypes(counts, NameOf));
  }

  [Fact]
  public void TopTypes_OnlyDocumentsWithoutAType_IsEmpty() =>
    Assert.Empty(WeeklyTypeChart.TopTypes([new(null, 7), new(A, 0)], NameOf));

  [Fact]
  public void Weekly_AcrossAYearsEnd_Has26MondaysUpToThisWeek()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Weekly(new DateOnly(2027, 1, 6), Weeks((0, 3)), []);

    Assert.Equal(26, chart.Starts.Count);
    Assert.Equal(new DateOnly(2027, 1, 4), chart.Starts[^1]);
    Assert.Equal(new DateOnly(2026, 12, 28), chart.Starts[^2]);
    Assert.All(chart.Starts, s => Assert.Equal(DayOfWeek.Monday, s.DayOfWeek));
    Assert.Equal(3, chart.TotalOf(24 - 1));
  }

  [Fact]
  public void Weekly_TypesAndTheRest_OtherIsWhatIsLeft()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Weekly(Today, Weeks((0, 10), (1, 4)), [new TypeCounts(A, "Invoice", 2, Weeks((0, 6))), new TypeCounts(B, "Form", 0, Weeks((0, 1), (1, 4)))]);

    Assert.Equal(["Invoice", "Form", "Other"], chart.Series.Select(s => s.Name));
    Assert.Equal([2, 0, null], chart.Series.Select(s => s.ColorSlot));
    Assert.Equal([6, 1, 3], chart.Series.Select(s => s.Values[^1]));
    Assert.Equal([0, 4, 0], chart.Series.Select(s => s.Values[^2]));
    Assert.Equal(10, chart.TotalOf(25));
  }

  [Fact]
  public void Weekly_TypesAboveAnApproximateTotal_OtherIsNeverNegative()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Weekly(Today, Weeks((0, 3000), (1, 5)), [new TypeCounts(A, "Invoice", 0, Weeks((0, 3100)))]);

    Assert.Equal(0, chart.Series[^1].Values[^1]);
    Assert.Equal(5, chart.Series[^1].Values[^2]);
  }

  [Fact]
  public void Weekly_NothingLeftOver_HasNoOther() =>
    Assert.Equal(["Invoice"], WeeklyTypeChart.Weekly(Today, Weeks((0, 3)), [new TypeCounts(A, "Invoice", 0, Weeks((0, 3)))]).Series.Select(s => s.Name));

  [Fact]
  public void Weekly_NoTypes_EverythingIsOther()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Weekly(Today, Weeks((0, 3)), []);

    Assert.Equal("Other", Assert.Single(chart.Series).Name);
    Assert.False(chart.IsEmpty);
  }

  [Fact]
  public void Weekly_NoDocuments_IsEmpty() => Assert.True(WeeklyTypeChart.Weekly(Today, Weeks(), []).IsEmpty);

  [Theory]
  [InlineData(0, true)]
  [InlineData(3, true)]
  [InlineData(4, false)]
  [InlineData(25, false)]
  public void HasLittleHistory_OldestDocument_OnlyInTheLastFourWeeks(int oldestWeeksAgo, bool expected) =>
    Assert.Equal(expected, WeeklyTypeChart.HasLittleHistory(Weeks((1, 2), (oldestWeeksAgo, 1)), Today));

  [Fact]
  public void HasLittleHistory_NoDocuments_IsFalse() => Assert.False(WeeklyTypeChart.HasLittleHistory(Weeks((0, 0)), Today));

  [Fact]
  public void ThisWeek_Totals_IsTheCurrentWeeksCount() => Assert.Equal(7, WeeklyTypeChart.ThisWeek(Weeks((1, 5), (0, 7)), Today));

  [Fact]
  public void ThisWeek_WeekWithoutABucket_IsZero() => Assert.Equal(0, WeeklyTypeChart.ThisWeek(Weeks((1, 5)), Today));

  [Fact]
  public void Daily_Totals_Has28DaysUpToToday()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Daily(Today, new FacetHistogram("day", "UTC", [new FacetHistogramBucket(Today, 4)]));

    Assert.True(chart.IsDaily);
    Assert.Equal(28, chart.Starts.Count);
    Assert.Equal(new DateOnly(2026, 11, 28), chart.Starts[0]);
    Assert.Equal(4, chart.TotalOf(27));
    Assert.Equal((Today, Today), chart.RangeOf(27));
    Assert.Equal("25 Dec 2026, so far", chart.LabelOf(27));
  }

  [Fact]
  public void RangeOf_Week_IsMondayToSunday() =>
    Assert.Equal((Monday, new DateOnly(2026, 12, 27)), WeeklyTypeChart.Weekly(Today, Weeks((0, 1)), []).RangeOf(25));

  [Fact]
  public void LabelOf_Weeks_OnlyTheCurrentOneIsSoFar()
  {
    WeeklyTypeChart chart = WeeklyTypeChart.Weekly(Today, Weeks((0, 1)), []);

    Assert.Equal("Week of 14 Dec 2026", chart.LabelOf(24));
    Assert.Equal("Week of 21 Dec 2026, so far", chart.LabelOf(25));
  }

  [Fact]
  public void Describe_Weeks_NamesTheSpanTheTotalsAndTheHighest() =>
    Assert.Equal(
      "Documents added per week, by type, 29 Jun 2026 to 27 Dec 2026; Invoice 6, Other 3; most in the week of 14 Dec 2026, 6",
      WeeklyTypeChart.Weekly(Today, Weeks((0, 3), (1, 6)), [new TypeCounts(A, "Invoice", 0, Weeks((1, 6)))]).Describe());
}