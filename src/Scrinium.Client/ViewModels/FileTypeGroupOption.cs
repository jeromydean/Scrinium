using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One file type group of the filters (UI-46), e.g. "Excel": a check box over its exact types, which show when the group is
/// opened. The selection is the types' own; the group only reflects and changes it. Leaving out the group leaves out all its types (SEARCH-23).
/// </summary>
public sealed partial class FileTypeGroupOption : CountedFilterOption, IFilterRow
{
  /// <summary>Creates the group over its types' check boxes.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public FileTypeGroupOption(SearchFileTypeGroup group, IReadOnlyList<SearchFileTypeOption> types)
  {
    ArgumentNullException.ThrowIfNull(group);
    ArgumentNullException.ThrowIfNull(types);
    Group = group;
    Types = types;
    foreach (SearchFileTypeOption type in types)
    {
      type.PropertyChanged += (_, e) =>
      {
        if (e.PropertyName == nameof(SearchFileTypeOption.State))
        {
          OnTypeChanged();
        }
      };
    }
  }

  /// <summary>The group.</summary>
  public SearchFileTypeGroup Group { get; }

  /// <inheritdoc />
  public override string Label => Group.Label;

  /// <summary>The check boxes of the group's exact types.</summary>
  public IReadOnlyList<SearchFileTypeOption> Types { get; }

  /// <summary><c>false</c> for a group of one type, which has nothing to open.</summary>
  public bool CanExpand => Types.Count > 1;

  /// <summary><c>true</c> while the exact types show.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ExpandName))]
  public partial bool IsExpanded { get; set; }

  /// <summary>The expander's accessible name and tooltip.</summary>
  public string ExpandName => (IsExpanded ? "Hide the types of " : "Show the types of ") + Label;

  /// <summary><c>true</c> with every type ticked, <c>false</c> with none or all left out, <c>null</c> with some ticked or left out.</summary>
  public bool? IsChecked => Types.All(t => t.IsSelected) ? true : Types.Any(t => t.IsSet) && !IsExcluded ? null : false;

  /// <inheritdoc />
  public bool IsExcluded => Types.All(t => t.IsExcluded);

  /// <inheritdoc />
  public string ExcludeText => FilterWords.ExcludeText(IsExcluded);

  /// <inheritdoc />
  public string ExcludeName => FilterWords.ExcludeName(Label, IsExcluded);

  /// <inheritdoc />
  public override string AccessibleLabel => IsExcluded ? FilterWords.LeftOutLabel(Label) : base.AccessibleLabel;

  ICommand IFilterRow.ToggleCommand => ToggleCommand;

  ICommand IFilterRow.ToggleExcludedCommand => ToggleExcludedCommand;

  /// <summary>Shows a count, or none while the group is left out or waits for the next one.</summary>
  /// <param name="count">The count, or <c>null</c> without an answer.</param>
  public void ShowCount(long? count) => Count = IsExcluded || Types.All(t => t.AwaitsCount) ? null : count;

  private void OnTypeChanged()
  {
    if (IsExcluded || Types.All(t => t.AwaitsCount))
    {
      Count = null;
    }

    OnPropertyChanged(nameof(IsChecked));
    OnPropertyChanged(nameof(IsExcluded));
    OnPropertyChanged(nameof(ExcludeText));
    OnPropertyChanged(nameof(ExcludeName));
    OnPropertyChanged(nameof(AccessibleLabel));
  }

  // Ticks every type, or turns them all off when they all were ticked or any is left out.
  [RelayCommand]
  private void Toggle() => SetAll(IsChecked == true || Types.Any(t => t.IsExcluded) ? FilterOptionState.Off : FilterOptionState.Picked);

  [RelayCommand]
  private void ToggleExcluded() => SetAll(IsExcluded ? FilterOptionState.Off : FilterOptionState.LeftOut);

  private void SetAll(FilterOptionState state)
  {
    foreach (SearchFileTypeOption type in Types)
    {
      type.State = state;
    }
  }
}