namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// When a loaded sample document is said to have been uploaded (UI-23a): spread over the last days, more towards
/// today, few on weekends, within working hours and never in the future. Pure, from the seed, the bundle group, the
/// number of days and the time of the run, so it doesn't depend on how many documents are loaded.
/// </summary>
public static class SampleUploadDate
{
  /// <summary>The first working hour.</summary>
  public const int FirstHour = 8;

  /// <summary>The hour by which every upload is done.</summary>
  public const int LastHour = 18;

  /// <summary>How many days after its group's first document a later one may follow.</summary>
  public const int MaxFollowDays = 3;

  private const double WeekendKept = 0.15;
  private const int Precision = 1_000_000;
  private const int MaxStepMinutes = 15;

  // A group's first upload is before 16:00, which leaves its later documents room until the end of the day.
  private const int FirstUploadMinutes = 8 * 60;

  // How long before the run a group's first upload is at least, so its later documents fit in between.
  private static readonly TimeSpan Room = TimeSpan.FromHours(1);

  /// <summary>The upload time of a group's first document.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="group">The bundle group (its first document's number).</param>
  /// <param name="days">Over how many days uploads are spread, at least 1.</param>
  /// <param name="now">The time of the run.</param>
  /// <param name="zone">The time zone of the working hours and weekends.</param>
  /// <returns>The time, in UTC and in whole seconds.</returns>
  public static DateTimeOffset First(int seed, int group, int days, DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
    ArgumentNullException.ThrowIfNull(zone);
    SampleFaker faker = new(seed, group, SampleFaker.UploadDatePurpose);
    DateTime local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
    DateOnly today = DateOnly.FromDateTime(local);

    // The density grows evenly from half the average at the start to one and a half times it today.
    double part = faker.Between(0, Precision - 1) / (double)Precision;
    double position = Math.Sqrt(0.25 + (2 * part)) - 0.5;
    int back = Math.Clamp((int)(days * (1 - position)), 0, days - 1);
    TimeOnly time = new TimeOnly(FirstHour, 0).Add(TimeSpan.FromSeconds(faker.Between(0, (FirstUploadMinutes * 60) - 1)));
    bool keepWeekend = faker.Chance(WeekendKept);

    if (!keepWeekend)
    {
      back = OffWeekend(today, back, days);
    }

    // Not yet that late today: the workday before instead.
    DateTimeOffset latest = now - Room;
    DateTimeOffset at = ToUtc(today.AddDays(-back), time, zone);
    if (at > latest)
    {
      back = back + 1 < days ? OffWeekend(today, back + 1, days) : back;
      at = ToUtc(today.AddDays(-back), time, zone);
    }

    return at > latest ? WholeSeconds(latest) : at;
  }

  /// <summary>The upload time of a group's later document: within <see cref="MaxFollowDays"/> days of the first, after the one before.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="group">The bundle group.</param>
  /// <param name="position">The document's position in the group, at least 2.</param>
  /// <param name="first">The group's first upload time.</param>
  /// <param name="now">The time of the run.</param>
  /// <param name="zone">The time zone of the working hours and weekends.</param>
  /// <returns>The time, in UTC.</returns>
  public static DateTimeOffset Later(int seed, int group, int position, DateTimeOffset first, DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(position, 2);
    ArgumentNullException.ThrowIfNull(zone);
    SampleFaker faker = new(seed, group, SampleFaker.UploadDatePurpose);

    // The same draw for every later document of the group, so they stay in order.
    int days = faker.Between(0, MaxFollowDays - 1);
    int step = faker.Between(3, MaxStepMinutes);
    DateTime firstLocal = TimeZoneInfo.ConvertTime(first, zone).DateTime;
    DateOnly day = DateOnly.FromDateTime(firstLocal).AddDays(days);
    DateTimeOffset start = IsWeekend(day) ? first : ToUtc(day, TimeOnly.FromDateTime(firstLocal), zone);
    start = start < first || start > now - Room ? first : start;
    DateTimeOffset at = start.AddMinutes((position - 1) * step);
    return at < now ? at : now;
  }

  // The number of days back of the nearest workday: Friday for a Saturday, Monday for a Sunday, inside the range.
  private static int OffWeekend(DateOnly today, int back, int days)
  {
    int[] moves = today.AddDays(-back).DayOfWeek switch
    {
      DayOfWeek.Saturday => [1, -2],
      DayOfWeek.Sunday => [-1, 2],
      _ => [0],
    };
    foreach (int move in moves)
    {
      if (back + move >= 0 && back + move < days)
      {
        return back + move;
      }
    }

    return back;
  }

  private static bool IsWeekend(DateOnly day) => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

  // Working hours are never skipped or repeated by a clock change, so the offset is always clear.
  private static DateTimeOffset ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
  {
    DateTime local = day.ToDateTime(time, DateTimeKind.Unspecified);
    return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
  }

  private static DateTimeOffset WholeSeconds(DateTimeOffset time) => new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
}