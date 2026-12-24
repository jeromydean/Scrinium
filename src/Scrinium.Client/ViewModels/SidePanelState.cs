using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The rules of a side panel (UI-38: the search filters, a document's Pages and Details), without any view. An open
/// panel is either docked, in the layout beside the content (<see cref="IsDocked"/>), or a flyout over the content
/// (<see cref="IsFlyout"/>). A pinned panel docks when it opens.
/// </summary>
public sealed partial class SidePanelState : ObservableObject
{
  // The panel was docked when docking became impossible, or was pinned since: it comes back when docking is possible again.
  private bool _dockAgain;

  /// <summary><c>true</c> when the person wants the panel docked while it is open. Hiding the panel keeps the pin.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsDocked), nameof(IsFlyout), nameof(DocksWhenOpen))]
  public partial bool IsPinned { get; private set; }

  /// <summary><c>true</c> while the panel is shown, docked or as a flyout.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsDocked), nameof(IsFlyout))]
  public partial bool IsOpen { get; set; }

  /// <summary>
  /// <c>false</c> while there is no room to dock (the narrow search, UI-19): the panel then only opens as a flyout.
  /// Losing the room closes the panel; getting it back opens it again when it was docked before and is still pinned.
  /// </summary>
  public bool CanDock
  {
    get;
    set
    {
      if (field == value)
      {
        return;
      }

      bool dockAgain = value ? _dockAgain && IsPinned : IsDocked;
      _dockAgain = !value && dockAgain;
      if (!value)
      {
        IsOpen = false;
      }

      field = value;
      OnPropertyChanged();
      OnPropertyChanged(nameof(DocksWhenOpen));
      OnPropertyChanged(nameof(IsDocked));
      OnPropertyChanged(nameof(IsFlyout));
      if (value && dockAgain)
      {
        IsOpen = true;
      }
    }
  } = true;

  /// <summary><c>true</c> when the panel belongs in the layout, open or not: it is pinned and there is room.</summary>
  public bool DocksWhenOpen => IsPinned && CanDock;

  /// <summary><c>true</c> while the panel is open in the layout, beside the content.</summary>
  public bool IsDocked => IsOpen && DocksWhenOpen;

  /// <summary><c>true</c> while the panel is open over the content.</summary>
  public bool IsFlyout => IsOpen && !DocksWhenOpen;

  /// <summary>Opens or closes the panel (its toggle button). The pin stays as it is.</summary>
  [RelayCommand]
  public void Toggle() => IsOpen = !IsOpen;

  /// <summary>Pins the panel, which docks it open, or unpins it, which leaves an open panel open as a flyout.</summary>
  [RelayCommand]
  public void TogglePin()
  {
    if (IsPinned)
    {
      IsPinned = false;
      return;
    }

    IsPinned = true;
    IsOpen = true;
  }

  /// <summary>
  /// Takes over a pin made elsewhere: the saved one at the start, another document's, or a reset. A pinned panel is
  /// docked open (once there is room), an unpinned one is closed.
  /// </summary>
  /// <param name="pinned">Whether the panel is pinned.</param>
  public void Restore(bool pinned)
  {
    if (!pinned)
    {
      IsOpen = false;
    }

    IsPinned = pinned;
    _dockAgain = pinned && !CanDock;
    if (pinned && CanDock)
    {
      IsOpen = true;
    }
  }

  /// <summary>Closes the panel when it is a flyout; a docked or closed panel stays as it is.</summary>
  /// <returns><c>true</c> when a flyout was closed.</returns>
  public bool Dismiss()
  {
    if (!IsFlyout)
    {
      return false;
    }

    IsOpen = false;
    return true;
  }
}