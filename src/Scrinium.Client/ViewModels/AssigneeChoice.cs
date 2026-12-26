using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the assignee picker (WORK-1): "Nobody", "Assign to me", a person or a group.</summary>
/// <param name="Id">The principal id; <c>null</c> for "Nobody".</param>
/// <param name="Name">The name.</param>
/// <param name="IsMe"><c>true</c> for the signed-in user.</param>
/// <param name="IsGroup"><c>true</c> for a group.</param>
/// <param name="MayNotOpen"><c>true</c> when the document's access list doesn't let them open it.</param>
public sealed record AssigneeChoice(Guid? Id, string Name, bool IsMe = false, bool IsGroup = false, bool MayNotOpen = false)
{
  /// <summary>The label of the signed-in user's entry.</summary>
  public const string MeLabel = "Assign to me";

  /// <summary>The note beside someone who may not be able to open the document.</summary>
  public const string MayNotOpenText = "may not be able to open";

  /// <summary>The entry that takes the assignee away.</summary>
  public static AssigneeChoice Nobody { get; } = new(null, "Nobody");

  /// <summary>The text shown.</summary>
  public string Label => IsMe ? MeLabel : Name;

  /// <summary>The entry's accessible name, e.g. "Assign to Dana Smith, may not be able to open".</summary>
  public string AccessibleName => (Id is null ? "Assign to nobody" : IsMe ? MeLabel : "Assign to " + Name) + (MayNotOpen ? ", " + MayNotOpenText : string.Empty);

  /// <summary>Makes the entry of an answer.</summary>
  /// <param name="assignee">The person or group.</param>
  /// <param name="showsAccess"><c>false</c> when the answer's access is about another document than the ones changed.</param>
  /// <exception cref="ArgumentNullException"><paramref name="assignee"/> is null.</exception>
  public static AssigneeChoice From(BundleAssignee assignee, bool showsAccess = true)
  {
    ArgumentNullException.ThrowIfNull(assignee);
    return new AssigneeChoice(assignee.Id, assignee.DisplayName, assignee.IsMe, assignee.Kind == BundleAccessEntry.GroupKind, showsAccess && assignee.MayOpen == false);
  }
}