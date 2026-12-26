namespace Scrinium.Core.Models;

/// <summary>A filter on one of the document's own dates (WORK-1): a named choice or a range of days, never both.</summary>
/// <param name="Choice">The named choice, or <c>null</c>.</param>
/// <param name="From">The first day of a range, or <c>null</c>.</param>
/// <param name="To">The last day (inclusive) of a range, or <c>null</c>.</param>
public sealed record DayFilter(DayChoice? Choice = null, DateOnly? From = null, DateOnly? To = null)
{
  /// <summary>No filter.</summary>
  public static DayFilter Any { get; } = new();

  /// <summary><c>true</c> when it filters nothing.</summary>
  public bool IsAny => Choice is null && From is null && To is null;
}