namespace Scrinium.Client.Api;

/// <summary>The named choices of the due, expiry and document date filters (WORK-1), as the API names them.</summary>
public static class DayChoiceNames
{
  /// <summary>Due before today, closed documents left out.</summary>
  public const string Overdue = "overdue";

  /// <summary>Today.</summary>
  public const string Today = "today";

  /// <summary>Today and the 6 days after.</summary>
  public const string Next7 = "next7";

  /// <summary>Today and the 29 days after.</summary>
  public const string Next30 = "next30";

  /// <summary>Today and the 89 days after.</summary>
  public const string Next90 = "next90";

  /// <summary>Expired before today.</summary>
  public const string Expired = "expired";

  /// <summary>This calendar month.</summary>
  public const string ThisMonth = "this_month";

  /// <summary>The calendar month before this one.</summary>
  public const string LastMonth = "last_month";

  /// <summary>This calendar year.</summary>
  public const string ThisYear = "this_year";

  /// <summary>The calendar year before this one.</summary>
  public const string LastYear = "last_year";

  /// <summary>Documents without the date.</summary>
  public const string None = "none";
}