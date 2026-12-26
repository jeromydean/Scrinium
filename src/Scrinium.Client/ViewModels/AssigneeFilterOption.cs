using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One "Assigned to" check box of the filters (WORK-1): "Me", "Unassigned", or a person or group by name, with a count.</summary>
public sealed partial class AssigneeFilterOption : CountedFilterOption
{
  /// <summary>The label of the option for documents assigned to nobody.</summary>
  public const string UnassignedLabel = "Unassigned";

  /// <summary>Creates an option, not selected, without a count.</summary>
  /// <param name="principalId">The person's or group's principal id; <c>null</c> for "Unassigned".</param>
  /// <param name="name">The display name.</param>
  /// <param name="isMe"><c>true</c> for the caller.</param>
  /// <param name="isGroup"><c>true</c> for a group.</param>
  /// <param name="isMyGroup"><c>true</c> for one of the caller's groups.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public AssigneeFilterOption(string? principalId, string name, bool isMe = false, bool isGroup = false, bool isMyGroup = false)
  {
    ArgumentNullException.ThrowIfNull(name);
    PrincipalId = principalId;
    Name = name;
    IsMe = isMe;
    IsGroup = isGroup;
    IsMyGroup = isMyGroup;
  }

  /// <summary>The principal id sent in <c>assignedTo</c>; <c>null</c> for "Unassigned".</summary>
  public string? PrincipalId { get; }

  /// <summary>The display name.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Label), nameof(AccessibleLabel))]
  public partial string Name { get; set; }

  /// <summary><c>true</c> for the caller.</summary>
  public bool IsMe { get; }

  /// <summary><c>true</c> for a group (shown with an icon).</summary>
  public bool IsGroup { get; }

  /// <summary><c>true</c> for one of the caller's groups, listed before the other names.</summary>
  public bool IsMyGroup { get; set; }

  /// <summary>The text shown: "Me" for the caller, else the name.</summary>
  public override string Label => IsMe ? UploaderFilterOption.MeLabel : Name;

  /// <summary><c>true</c> when the option is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}