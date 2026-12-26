using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleUploadDateTests
{
  private const int Groups = 4000;
  private const int Days = 190;

  private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

  // A Friday, 15:00 in New York.
  private static readonly DateTimeOffset Now = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);

  private static readonly DateTime[] Local = [.. Enumerable.Range(1, Groups).Select(g => TimeZoneInfo.ConvertTime(First(g), NewYork).DateTime)];

  [Fact]
  public void First_ManyGroups_StaysInTheRangeWithinWorkingHours()
  {
    DateTime oldest = new DateTime(2026, 12, 25).AddDays(-(Days - 1));

    Assert.All(Local, at => Assert.InRange(at, oldest, new DateTime(2026, 12, 25, 15, 0, 0)));
    Assert.All(Local, at => Assert.InRange(at.Hour, SampleUploadDate.FirstHour, SampleUploadDate.LastHour - 1));
  }

  [Theory]
  [InlineData("2026-12-25T13:05:00Z", 190)]
  [InlineData("2026-12-21T05:01:00Z", 190)]
  [InlineData("2026-12-25T13:05:00Z", 1)]
  [InlineData("2026-12-27T06:00:00Z", 2)]
  public void First_AndLater_AreNeverInTheFuture(string now, int days)
  {
    DateTimeOffset at = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture);
    for (int group = 1; group <= 1000; group++)
    {
      DateTimeOffset first = SampleUploadDate.First(1, group, days, at, NewYork);

      Assert.True(first <= at);
      Assert.True(SampleUploadDate.Later(1, group, 4, first, at, NewYork) <= at);
    }
  }

  [Fact]
  public void First_Weekends_GetFew()
  {
    int weekend = Local.Count(at => at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);

    // Two days of seven, but only about one in twenty documents.
    Assert.InRange(weekend / (double)Groups, 0.01, 0.08);
  }

  [Fact]
  public void First_RecentHalf_GetsClearlyMoreThanTheOlder()
  {
    DateTime middle = new DateTime(2026, 12, 25).AddDays(-Days / 2);

    Assert.InRange(Local.Count(at => at >= middle) / (double)Groups, 0.58, 0.67);
  }

  [Fact]
  public void First_DefaultSetAndSpread_LeavesNoneOf26WeeksEmpty()
  {
    DateTime thisMonday = new(2026, 12, 21);
    int[] groups = [.. SampleCorpus.Enumerate(1, 1000).Where(d => d.CreatesBundle).Select(d => d.Number)];

    HashSet<int> weeks = [.. groups.Select(g => (int)Math.Floor((TimeZoneInfo.ConvertTime(First(g), NewYork).DateTime - thisMonday).TotalDays / 7))];

    Assert.All(Enumerable.Range(-25, 26), week => Assert.Contains(week, weeks));
  }

  [Fact]
  public void Later_Positions_FollowInOrderWithinThreeDays()
  {
    for (int group = 1; group <= 1000; group++)
    {
      DateTimeOffset first = First(group);
      DateTimeOffset before = first;
      for (int position = 2; position <= 4; position++)
      {
        DateTimeOffset at = SampleUploadDate.Later(1, group, position, first, Now, NewYork);

        Assert.True(at > before);
        Assert.True(at - first <= TimeSpan.FromDays(SampleUploadDate.MaxFollowDays));
        before = at;
      }
    }
  }

  [Fact]
  public void First_SameArguments_GivesTheSameTimeAndAnotherSeedAnother()
  {
    Assert.Equal(First(7), First(7));
    Assert.NotEqual(First(7), SampleUploadDate.First(2, 7, Days, Now, NewYork));
  }

  [Fact]
  public void First_NoDays_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleUploadDate.First(1, 1, 0, Now, NewYork));
  }

  private static DateTimeOffset First(int group) => SampleUploadDate.First(1, group, Days, Now, NewYork);
}