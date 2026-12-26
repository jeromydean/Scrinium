namespace Scrinium.Client.Api;

/// <summary>
/// What a filter by one of a document's days asks for (WORK-1): a named choice, or a range with one or two ends. Nothing
/// is sent while it is empty.
/// </summary>
/// <param name="Choice">One of <see cref="DayChoiceNames"/>, or <c>null</c>.</param>
/// <param name="From">The range's first day, or <c>null</c>.</param>
/// <param name="To">The range's last day, or <c>null</c>.</param>
public sealed record DaySelection(string? Choice = null, DateOnly? From = null, DateOnly? To = null)
{
  /// <summary>No filter.</summary>
  public static DaySelection None { get; } = new();

  /// <summary><c>true</c> when nothing is asked for.</summary>
  public bool IsEmpty => Choice is null && From is null && To is null;
}