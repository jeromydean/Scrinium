namespace Scrinium.Core.Models;

/// <summary>Which of the status, assignee and date values are set on any document the caller can see (WORK-1).</summary>
/// <param name="Status">A document has a status.</param>
/// <param name="AssignedTo">A document is assigned.</param>
/// <param name="DocumentDate">A document has a document date.</param>
/// <param name="Due">A document has a due date.</param>
/// <param name="Expires">A document has an expiry date.</param>
public sealed record UsedFilters(bool Status, bool AssignedTo, bool DocumentDate, bool Due, bool Expires)
{
  /// <summary>Nothing is set.</summary>
  public static UsedFilters None { get; } = new(false, false, false, false, false);
}