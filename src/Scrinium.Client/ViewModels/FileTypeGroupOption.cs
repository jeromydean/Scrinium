using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One file type group of the filters (UI-46), e.g. "Excel": a check box over its exact types, which show when the group is
/// opened. The selection is the types' own; the group only reflects and changes it.
/// </summary>
public sealed partial class FileTypeGroupOption : CountedFilterOption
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
        if (e.PropertyName == nameof(SearchFileTypeOption.IsSelected))
        {
          OnPropertyChanged(nameof(IsChecked));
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

  /// <summary><c>true</c> with every type ticked, <c>false</c> with none, <c>null</c> with some.</summary>
  public bool? IsChecked => Types.All(t => t.IsSelected) ? true : Types.Any(t => t.IsSelected) ? null : false;

  /// <summary>The group's check box was clicked: ticks every type, or unticks them all when they all were.</summary>
  [RelayCommand]
  private void Toggle()
  {
    bool select = IsChecked != true;
    foreach (SearchFileTypeOption type in Types)
    {
      type.IsSelected = select;
    }
  }
}