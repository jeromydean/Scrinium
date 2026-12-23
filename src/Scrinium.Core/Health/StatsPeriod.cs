namespace Scrinium.Core.Health;

/// <summary>
/// A run of whole days in a time zone (ADMIN-1's charts): from the start of <see cref="FirstDay"/> to the end of
/// <see cref="LastDay"/>, so the days are the admin's days.
/// </summary>
public sealed record StatsPeriod
{
  /// <summary>The most days a chart asks for.</summary>
  public const int MaxDays = 90;

  /// <summary>Creates the period.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="days"/> is below 1 or above <see cref="MaxDays"/>.</exception>
  public StatsPeriod(DateOnly firstDay, int days, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(days, MaxDays);
    FirstDay = firstDay;
    Days = days;
    Zone = zone;
  }

  /// <summary>The first day.</summary>
  public DateOnly FirstDay { get; }

  /// <summary>How many days.</summary>
  public int Days { get; }

  /// <summary>The time zone the days are in.</summary>
  public TimeZoneInfo Zone { get; }

  /// <summary>The last day.</summary>
  public DateOnly LastDay => FirstDay.AddDays(Days - 1);

  /// <summary>When the period starts, in UTC.</summary>
  public DateTime StartUtc => StartOf(FirstDay);

  /// <summary>When the period ends (the start of the day after <see cref="LastDay"/>), in UTC.</summary>
  public DateTime EndUtc => StartOf(FirstDay.AddDays(Days));

  /// <summary>The <paramref name="days"/> days ending today in <paramref name="zone"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="days"/> is below 1 or above <see cref="MaxDays"/>.</exception>
  public static StatsPeriod EndingToday(DateTimeOffset now, int days, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(days, MaxDays);
    return new StatsPeriod(today.AddDays(1 - days), days, zone);
  }

  /// <summary>The day in <see cref="Zone"/> that a UTC time falls on.</summary>
  public DateOnly DayOf(DateTime utc) =>
    DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone));

  // A day starting in a gap (a clock moved forward at midnight) starts at the first valid time after it.
  private DateTime StartOf(DateOnly day)
  {
    DateTime local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
    while (Zone.IsInvalidTime(local))
    {
      local = local.AddMinutes(15);
    }

    return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
  }
}