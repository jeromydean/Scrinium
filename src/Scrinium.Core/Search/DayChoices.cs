using Scrinium.Core.Models;

namespace Scrinium.Core.Search;

/// <summary>
/// The named choices of the due, expires and document date filters (WORK-1): their names in the API and the days each
/// covers. Pure; "today" is the caller's day, and the dates themselves are plain days without a time zone.
/// </summary>
public static class DayChoices
{
  /// <summary>The choices of the due date.</summary>
  public static IReadOnlyList<DayChoice> Due { get; } = [DayChoice.Overdue, DayChoice.Today, DayChoice.Next7Days, DayChoice.Next30Days, DayChoice.None];

  /// <summary>The choices of the expiry date.</summary>
  public static IReadOnlyList<DayChoice> Expires { get; } = [DayChoice.Expired, DayChoice.Next30Days, DayChoice.Next90Days, DayChoice.None];

  /// <summary>The choices of the document date.</summary>
  public static IReadOnlyList<DayChoice> DocumentDate { get; } = [DayChoice.ThisMonth, DayChoice.LastMonth, DayChoice.ThisYear, DayChoice.LastYear, DayChoice.None];

  /// <summary>The choice's name in the API, e.g. <c>next7</c>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="choice"/> is unknown.</exception>
  public static string NameOf(DayChoice choice) => choice switch
  {
    DayChoice.None => "none",
    DayChoice.Overdue => "overdue",
    DayChoice.Today => "today",
    DayChoice.Next7Days => "next7",
    DayChoice.Next30Days => "next30",
    DayChoice.Next90Days => "next90",
    DayChoice.Expired => "expired",
    DayChoice.ThisMonth => "this_month",
    DayChoice.LastMonth => "last_month",
    DayChoice.ThisYear => "this_year",
    DayChoice.LastYear => "last_year",
    _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Unknown day choice."),
  };

  /// <summary>Reads one of <paramref name="allowed"/> by its name (case ignored); <c>null</c> for anything else.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="allowed"/> is null.</exception>
  public static DayChoice? Parse(IReadOnlyList<DayChoice> allowed, string? name)
  {
    ArgumentNullException.ThrowIfNull(allowed);
    foreach (DayChoice choice in allowed)
    {
      if (string.Equals(NameOf(choice), name?.Trim(), StringComparison.OrdinalIgnoreCase))
      {
        return choice;
      }
    }

    return null;
  }

  /// <summary>The first and last day (inclusive) of <paramref name="choice"/>; a missing side is open, and <see cref="DayChoice.None"/> has neither.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="choice"/> is unknown.</exception>
  public static (DateOnly? From, DateOnly? To) DaysOf(DayChoice choice, DateOnly today)
  {
    DateOnly month = new(today.Year, today.Month, 1);
    return choice switch
    {
      DayChoice.None => (null, null),
      DayChoice.Overdue or DayChoice.Expired => (null, today.AddDays(-1)),
      DayChoice.Today => (today, today),
      DayChoice.Next7Days => (today, today.AddDays(6)),
      DayChoice.Next30Days => (today, today.AddDays(29)),
      DayChoice.Next90Days => (today, today.AddDays(89)),
      DayChoice.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
      DayChoice.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
      DayChoice.ThisYear => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
      DayChoice.LastYear => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
      _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Unknown day choice."),
    };
  }
}