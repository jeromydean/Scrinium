using CommunityToolkit.Mvvm.ComponentModel;

namespace Scrinium.Client.ViewModels;

/// <summary>One "Uploaded by" check box of the filter panel (POC-6, UI-11): "Me" or an uploader by name, with a count.</summary>
public sealed partial class UploaderFilterOption : ObservableObject
{
  /// <summary>The label of the caller's own option.</summary>
  public const string MeLabel = "Me";

  /// <summary>Creates an option, not selected, without a count.</summary>
  /// <param name="principalId">The uploader's principal id.</param>
  /// <param name="name">The uploader's display name.</param>
  /// <param name="isMe"><c>true</c> for the caller.</param>
  /// <exception cref="ArgumentException"><paramref name="principalId"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public UploaderFilterOption(string principalId, string name, bool isMe)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
    ArgumentNullException.ThrowIfNull(name);
    PrincipalId = principalId;
    Name = name;
    IsMe = isMe;
  }

  /// <summary>The uploader's principal id, sent in <c>uploadedBy</c>.</summary>
  public string PrincipalId { get; }

  /// <summary>The uploader's display name.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Label), nameof(AccessibleLabel))]
  public partial string Name { get; set; }

  /// <summary><c>true</c> for the caller.</summary>
  public bool IsMe { get; }

  /// <summary>The text shown: "Me" for the caller, else the name.</summary>
  public string Label => IsMe ? MeLabel : Name;

  /// <summary>How many documents of the current results this person uploaded, or <c>null</c> while unknown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CountText), nameof(HasCount), nameof(IsZeroCount), nameof(AccessibleLabel))]
  public partial long? Count { get; set; }

  /// <summary>The count beside the option, or empty while unknown.</summary>
  public string CountText => FacetCountText.Of(Count);

  /// <summary><c>true</c> when a count is known.</summary>
  public bool HasCount => Count is not null;

  /// <summary><c>true</c> when the count is 0 (shown fainter; the option stays clickable).</summary>
  public bool IsZeroCount => Count == 0;

  /// <summary>The label for the accessible name, with the count when known (<see cref="FacetCountText.AccessibleLabel"/>).</summary>
  public string AccessibleLabel => FacetCountText.AccessibleLabel(Label, Count);

  /// <summary><c>true</c> when the option is ticked.</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }
}