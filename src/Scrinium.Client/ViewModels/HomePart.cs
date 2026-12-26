using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>How a part of Home stands (UI-23a). Each part loads, fails and is tried again by itself.</summary>
public sealed partial class HomePart : ObservableObject
{
  private readonly Func<Task> _retry;

  /// <summary>Creates the part.</summary>
  /// <param name="retry">Loads it again.</param>
  public HomePart(Func<Task> retry)
  {
    ArgumentNullException.ThrowIfNull(retry);
    _retry = retry;
  }

  /// <summary><c>true</c> once it has an answer to show; it stays shown while it is loaded again.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsShown), nameof(IsWaiting))]
  public partial bool IsLoaded { get; internal set; }

  /// <summary><c>true</c> when the last load failed.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsShown), nameof(IsWaiting))]
  public partial bool HasFailed { get; internal set; }

  /// <summary>Whether its content shows.</summary>
  public bool IsShown => IsLoaded && !HasFailed;

  /// <summary>Whether its first answer is still on its way.</summary>
  public bool IsWaiting => !IsLoaded && !HasFailed;

  /// <summary>"Try again".</summary>
  [RelayCommand]
  private Task RetryAsync() => _retry();

  internal void Reset()
  {
    IsLoaded = false;
    HasFailed = false;
  }
}