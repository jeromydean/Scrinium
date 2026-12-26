using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>
/// The rules of statuses (WORK-1): what a status may be called, which ones a document type may list, and which one a
/// document gets with a type. Pure; each <c>Validate</c> method returns a message for a 400.
/// </summary>
public static class StatusRules
{
  /// <summary>The longest status name.</summary>
  public const int MaxNameLength = 80;

  /// <summary>The longest description.</summary>
  public const int MaxDescriptionLength = 200;

  /// <summary>The most statuses that may be active at once.</summary>
  public const int MaxActive = 100;

  /// <summary>The most statuses one document type may list.</summary>
  public const int MaxPerType = 20;

  /// <summary>The message for an unknown category.</summary>
  public const string BadCategoryMessage = "The category must be one of new, in_progress, done, canceled.";

  /// <summary>The message for a type's list that is too long or names a status twice.</summary>
  public const string BadTypeStatusesMessage = "A document type can have at most 20 statuses, each once.";

  /// <summary>The message when <see cref="MaxActive"/> statuses are active already.</summary>
  public const string TooManyActiveMessage = "There can be at most 100 active statuses; archive one first.";

  /// <summary>Checks a status name.</summary>
  public static string? ValidateName(string? name) => ListText.ValidateName(name, MaxNameLength);

  /// <summary>Checks a description.</summary>
  public static string? ValidateDescription(string? description) => ListText.ValidateDescription(description, MaxDescriptionLength);

  /// <summary>Checks a document type's list: at most <see cref="MaxPerType"/>, each once.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="statusIds"/> is null.</exception>
  public static string? ValidateTypeStatuses(IReadOnlyCollection<Identity> statusIds)
  {
    ArgumentNullException.ThrowIfNull(statusIds);
    return statusIds.Count > MaxPerType || statusIds.Distinct().Count() != statusIds.Count ? BadTypeStatusesMessage : null;
  }

  /// <summary>Returns the category's name as stored and sent: <c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="category"/> is unknown.</exception>
  public static string CategoryName(StatusCategory category) => category switch
  {
    StatusCategory.New => "new",
    StatusCategory.InProgress => "in_progress",
    StatusCategory.Done => "done",
    StatusCategory.Canceled => "canceled",
    _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown status category."),
  };

  /// <summary>Reads a category by its name (case ignored).</summary>
  public static bool TryParseCategory(string? value, out StatusCategory category)
  {
    string? name = ListText.Normalize(value);
    foreach (StatusCategory candidate in Enum.GetValues<StatusCategory>())
    {
      if (string.Equals(CategoryName(candidate), name, StringComparison.OrdinalIgnoreCase))
      {
        category = candidate;
        return true;
      }
    }

    category = default;
    return false;
  }

  /// <summary><c>true</c> for Done and Canceled: nothing is left to do. A document without a status counts as open.</summary>
  public static bool IsClosed(StatusCategory category) => category is StatusCategory.Done or StatusCategory.Canceled;

  /// <summary>
  /// The status a document has after it gets a type: the one it has when the type also uses it, else the type's first
  /// active status, else none.
  /// </summary>
  /// <param name="current">The status the document has, or <c>null</c>.</param>
  /// <param name="typeStatuses">The type's statuses in order (empty for no type).</param>
  /// <exception cref="ArgumentNullException"><paramref name="typeStatuses"/> is null.</exception>
  public static Identity? AfterTypeChange(Identity? current, IReadOnlyList<Status> typeStatuses)
  {
    ArgumentNullException.ThrowIfNull(typeStatuses);
    return current is not null && typeStatuses.Any(s => s.Id == current)
      ? current
      : typeStatuses.FirstOrDefault(s => !s.IsArchived)?.Id;
  }

  /// <summary>Whether <paramref name="statusId"/> may be picked for a document whose type has <paramref name="typeStatuses"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static bool CanPick(Identity statusId, IReadOnlyList<Status> typeStatuses)
  {
    ArgumentNullException.ThrowIfNull(statusId);
    ArgumentNullException.ThrowIfNull(typeStatuses);
    return typeStatuses.Any(s => s.Id == statusId && !s.IsArchived);
  }
}