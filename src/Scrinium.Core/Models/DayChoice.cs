namespace Scrinium.Core.Models;

/// <summary>A named choice of one of the document's own dates (WORK-1): due, expires or document date.</summary>
public enum DayChoice
{
  /// <summary>The document has no such date.</summary>
  None,

  /// <summary>Due before today, on a document that isn't closed.</summary>
  Overdue,

  /// <summary>Due today.</summary>
  Today,

  /// <summary>Today and the 6 days after.</summary>
  Next7Days,

  /// <summary>Today and the 29 days after.</summary>
  Next30Days,

  /// <summary>Today and the 89 days after.</summary>
  Next90Days,

  /// <summary>Expired before today.</summary>
  Expired,

  /// <summary>In the calendar month of today.</summary>
  ThisMonth,

  /// <summary>In the calendar month before.</summary>
  LastMonth,

  /// <summary>In the calendar year of today.</summary>
  ThisYear,

  /// <summary>In the calendar year before.</summary>
  LastYear,
}