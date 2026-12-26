using Scrinium.Core.Metadata;

namespace Scrinium.Core.Models;

/// <summary>
/// What the status and date filters need to know besides the request (WORK-1): the caller's day, and which statuses are in
/// which category. The index holds only status ids, so moving a status to another category re-indexes nothing.
/// </summary>
/// <param name="Today">The day it is for the caller.</param>
/// <param name="Categories">The category of every status, archived ones included, by status id.</param>
public sealed record SearchWorkContext(DateOnly Today, IReadOnlyDictionary<Guid, StatusCategory> Categories)
{
  /// <summary>The ids of the statuses in Done and Canceled.</summary>
  public IReadOnlyList<Guid> ClosedStatusIds => Categories.Where(c => StatusRules.IsClosed(c.Value)).Select(c => c.Key).Order().ToList();

  /// <summary>The ids of the statuses in any of <paramref name="categories"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="categories"/> is null.</exception>
  public IReadOnlyList<Guid> IdsIn(IReadOnlyCollection<StatusCategory> categories)
  {
    ArgumentNullException.ThrowIfNull(categories);
    return Categories.Where(c => categories.Contains(c.Value)).Select(c => c.Key).Order().ToList();
  }
}