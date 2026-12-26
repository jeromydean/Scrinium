using System.Globalization;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.Core.Tests;

// WORK-1: the named date choices, on the caller's day.
public sealed class DayChoicesTests
{
  [Theory]
  [InlineData(DayChoice.Overdue, "2026-12-26", null, "2026-12-25")]
  [InlineData(DayChoice.Expired, "2026-12-26", null, "2026-12-25")]
  [InlineData(DayChoice.Today, "2026-12-26", "2026-12-26", "2026-12-26")]
  [InlineData(DayChoice.Next7Days, "2026-12-26", "2026-12-26", "2027-01-01")]
  [InlineData(DayChoice.Next30Days, "2026-12-26", "2026-12-26", "2027-01-24")]
  [InlineData(DayChoice.Next90Days, "2026-12-26", "2026-12-26", "2027-03-25")]
  [InlineData(DayChoice.ThisMonth, "2024-02-10", "2024-02-01", "2024-02-29")]
  [InlineData(DayChoice.LastMonth, "2027-01-31", "2026-12-01", "2026-12-31")]
  [InlineData(DayChoice.ThisYear, "2026-12-26", "2026-01-01", "2026-12-31")]
  [InlineData(DayChoice.LastYear, "2026-12-26", "2025-01-01", "2025-12-31")]
  [InlineData(DayChoice.None, "2026-12-26", null, null)]
  public void DaysOf_Choice_IsItsFirstAndLastDay(DayChoice choice, string today, string? from, string? to)
  {
    Assert.Equal((Day(from), Day(to)), DayChoices.DaysOf(choice, Day(today) ?? default));
  }

  [Fact]
  public void Parse_EveryChoiceOfEachList_RoundTrips()
  {
    foreach (IReadOnlyList<DayChoice> list in new[] { DayChoices.Due, DayChoices.Expires, DayChoices.DocumentDate })
    {
      Assert.All(list, c => Assert.Equal(c, DayChoices.Parse(list, DayChoices.NameOf(c))));
    }
  }

  [Theory]
  [InlineData("expired")]
  [InlineData("")]
  [InlineData(null)]
  public void Parse_ChoiceOfAnotherListOrNothing_ReturnsNull(string? name) => Assert.Null(DayChoices.Parse(DayChoices.Due, name));

  private static DateOnly? Day(string? text) => text is null ? null : DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}