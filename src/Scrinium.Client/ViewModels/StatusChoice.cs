using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of a status picker (WORK-1): a status, or "No status".</summary>
/// <param name="Id">The status's id; <c>null</c> for "No status".</param>
/// <param name="Name">The name shown.</param>
/// <param name="Category">One of <see cref="StatusCategories"/>, which sets the colour; <c>null</c> for "No status".</param>
/// <param name="IsCurrent"><c>true</c> for the document's status now.</param>
public sealed record StatusChoice(Guid? Id, string Name, string? Category, bool IsCurrent = false)
{
  /// <summary>Returns the choices whose name has <paramref name="filter"/> (case ignored): the statuses in their order, "No status" last.</summary>
  /// <param name="statuses">The statuses to choose from.</param>
  /// <param name="filter">The typed text.</param>
  /// <param name="currentId">The document's status now, or <c>null</c>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="statuses"/> is null.</exception>
  public static IReadOnlyList<StatusChoice> Matching(IEnumerable<StatusSummary> statuses, string? filter, Guid? currentId = null)
  {
    ArgumentNullException.ThrowIfNull(statuses);
    string text = filter?.Trim() ?? string.Empty;
    return
    [
      .. statuses.Select(s => new StatusChoice(s.Id, s.Name, s.Category, s.Id == currentId))
        .Append(new StatusChoice(null, StatusFilterViewModel.NoStatusName, null))
        .Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)),
    ];
  }

  /// <summary>
  /// Returns the choice Enter picks: the first status shown, "No status" only when it is the only match, and nothing for an
  /// empty box, so Enter never changes a status by accident.
  /// </summary>
  /// <param name="shown">The choices shown.</param>
  /// <param name="filter">The typed text.</param>
  /// <exception cref="ArgumentNullException"><paramref name="shown"/> is null.</exception>
  public static StatusChoice? FirstMatch(IReadOnlyCollection<StatusChoice> shown, string? filter)
  {
    ArgumentNullException.ThrowIfNull(shown);
    return string.IsNullOrWhiteSpace(filter) ? null : shown.FirstOrDefault(c => c.Id is not null) ?? shown.FirstOrDefault();
  }

  /// <summary>The entry's accessible name, e.g. "Set the status to Approved".</summary>
  public string AccessibleName => (Id is null ? "Clear the status" : "Set the status to " + Name) + (IsCurrent ? ", current" : string.Empty);
}