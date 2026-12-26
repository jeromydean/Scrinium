namespace Scrinium.Client.Api;

/// <summary>
/// Which of the optional properties at least one document the caller can see has (WORK-1, <c>GET /api/search/used-filters</c>);
/// a filter nothing uses is hidden.
/// </summary>
/// <param name="Status">Whether a document has a status.</param>
/// <param name="AssignedTo">Whether a document is assigned to someone.</param>
/// <param name="DocumentDate">Whether a document has a document date.</param>
/// <param name="Due">Whether a document has a due date.</param>
/// <param name="Expires">Whether a document has an expiry date.</param>
public sealed record UsedFilters(bool Status, bool AssignedTo, bool DocumentDate, bool Due, bool Expires)
{
  /// <summary>Nothing is used.</summary>
  public static UsedFilters None { get; } = new(false, false, false, false, false);
}