namespace Scrinium.Core.Models;

/// <summary>
/// The days and interval of the uploads histogram (POC-6): the selected Uploaded range, or the last 30 days, with
/// a bar per day for spans up to <see cref="MaxDaySpan"/> days, per week up to <see cref="MaxWeekSpan"/> days, otherwise per month.
/// </summary>
/// <param name="From">The first day, inclusive.</param>
/// <param name="To">The last day, inclusive.</param>
/// <param name="Interval">The period of each bar.</param>
public sealed record UploadHistogramSpan(DateOnly From, DateOnly To, HistogramInterval Interval)
{
  /// <summary>How many days the span covers when no Uploaded range is set.</summary>
  public const int DefaultDays = 30;

  /// <summary>The longest span with a bar per day.</summary>
  public const int MaxDaySpan = 62;

  /// <summary>The longest span with a bar per week.</summary>
  public const int MaxWeekSpan = 366;

  /// <summary>
  /// The span for an Uploaded range. A missing <paramref name="to"/> is <paramref name="today"/> (or
  /// <paramref name="from"/> when that is later); a missing <paramref name="from"/> is <see cref="DefaultDays"/> days
  /// ending on <c>to</c>. The interval follows the span's length, and week and month spans widen to whole weeks
  /// (Monday to Sunday) and whole months.
  /// </summary>
  /// <param name="from">The Uploaded range's first day, or <c>null</c>.</param>
  /// <param name="to">The Uploaded range's last day, or <c>null</c>.</param>
  /// <param name="today">The caller's day, in their time zone.</param>
  /// <exception cref="ArgumentException"><paramref name="from"/> is after <paramref name="to"/>.</exception>
  public static UploadHistogramSpan For(DateOnly? from, DateOnly? to, DateOnly today)
  {
    DateOnly last = to ?? (from is DateOnly start && start > today ? start : today);
    DateOnly first = from ?? last.AddDays(-(DefaultDays - 1));
    if (first > last)
    {
      throw new ArgumentException("The first day must not be after the last day.", nameof(from));
    }

    int days = last.DayNumber - first.DayNumber + 1;
    if (days <= MaxDaySpan)
    {
      return new UploadHistogramSpan(first, last, HistogramInterval.Day);
    }

    if (days <= MaxWeekSpan)
    {
      return new UploadHistogramSpan(StartOfWeek(first), StartOfWeek(last).AddDays(6), HistogramInterval.Week);
    }

    return new UploadHistogramSpan(
      new DateOnly(first.Year, first.Month, 1),
      new DateOnly(last.Year, last.Month, DateTime.DaysInMonth(last.Year, last.Month)),
      HistogramInterval.Month);
  }

  /// <summary>The Monday on or before <paramref name="day"/>.</summary>
  public static DateOnly StartOfWeek(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}