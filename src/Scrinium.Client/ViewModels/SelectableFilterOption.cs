using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// An option of a filter list that can be picked or left out (SEARCH-23). Listeners watch <see cref="State"/>, so one user
/// action is one change.
/// </summary>
public abstract partial class SelectableFilterOption : CountedFilterOption, IFilterRow
{
  /// <summary>What the option does.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSelected), nameof(IsChecked), nameof(IsExcluded), nameof(IsSet), nameof(ExcludeText), nameof(ExcludeName), nameof(AccessibleLabel))]
  public partial FilterOptionState State { get; set; }

  /// <summary><c>true</c> when the option is picked. Setting <c>false</c> leaves a left-out option as it is.</summary>
  public bool IsSelected
  {
    get => State == FilterOptionState.Picked;
    set
    {
      if (value)
      {
        State = FilterOptionState.Picked;
      }
      else if (IsSelected)
      {
        State = FilterOptionState.Off;
      }
    }
  }

  /// <inheritdoc />
  public bool? IsChecked => IsSelected;

  /// <inheritdoc />
  public bool IsExcluded => State == FilterOptionState.LeftOut;

  /// <summary><c>true</c> when the option is picked or left out.</summary>
  public bool IsSet => State != FilterOptionState.Off;

  /// <summary>
  /// <c>true</c> from the moment an option stops being left out until the next counts: the ones shown were made without its
  /// documents, so they can't say how many it has.
  /// </summary>
  public bool AwaitsCount { get; private set; }

  /// <summary>Whether a list keeps the option whatever its count.</summary>
  public bool IsKept => IsSet || AwaitsCount;

  /// <inheritdoc />
  public string ExcludeText => FilterWords.ExcludeText(IsExcluded);

  /// <inheritdoc />
  public string ExcludeName => FilterWords.ExcludeName(Label, IsExcluded);

  /// <inheritdoc />
  public override string AccessibleLabel => IsExcluded ? FilterWords.LeftOutLabel(Label) : base.AccessibleLabel;

  ICommand IFilterRow.ToggleCommand => ToggleCommand;

  ICommand IFilterRow.ToggleExcludedCommand => ToggleExcludedCommand;

  /// <summary>Shows a count, or none while the option is left out or waits for the next one.</summary>
  /// <param name="count">The count, or <c>null</c> without an answer.</param>
  public void ShowCount(long? count) => Count = IsExcluded || AwaitsCount ? null : count;

  /// <summary>New counts are here (or failed), so the option has nothing to wait for.</summary>
  public void StopAwaitingCount() => AwaitsCount = false;

  partial void OnStateChanged(FilterOptionState oldValue, FilterOptionState newValue)
  {
    AwaitsCount = newValue != FilterOptionState.LeftOut && (AwaitsCount || oldValue == FilterOptionState.LeftOut);
    if (IsExcluded || AwaitsCount)
    {
      Count = null;
    }
  }

  /// <summary>The box or chip was clicked: a left-out option is turned off, not picked.</summary>
  [RelayCommand]
  private void Toggle() => State = IsSet ? FilterOptionState.Off : FilterOptionState.Picked;

  /// <summary>"Leave out", or the minus key.</summary>
  [RelayCommand]
  private void ToggleExcluded() => State = IsExcluded ? FilterOptionState.Off : FilterOptionState.LeftOut;
}