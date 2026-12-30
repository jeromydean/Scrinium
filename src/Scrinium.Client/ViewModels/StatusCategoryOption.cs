using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One status category of the filters (WORK-1), e.g. "In progress": a three-state check box over its statuses, which show when
/// it is opened. A category ticked or left out (SEARCH-23) as a whole is sent as the category, so it also covers statuses added later.
/// </summary>
public sealed partial class StatusCategoryOption : CountedFilterOption, IFilterRow
{
  // Every status of the category, archived ones included; VisibleStatuses shows some of them.
  private IReadOnlyList<MetadataFilterOption> _statuses = [];
  private bool _changing;

  /// <summary>Creates the category, not ticked, without statuses.</summary>
  /// <param name="category">One of <see cref="StatusCategories"/>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="category"/> is null.</exception>
  public StatusCategoryOption(string category)
  {
    ArgumentNullException.ThrowIfNull(category);
    Category = category;
  }

  /// <summary>Raised once per change of what is ticked.</summary>
  public event EventHandler? Changed;

  /// <summary>The category as the API names it.</summary>
  public string Category { get; }

  /// <inheritdoc />
  public override string Label => StatusCategories.Label(Category);

  /// <summary>Every status of the category, archived ones included, by name.</summary>
  public IReadOnlyList<MetadataFilterOption> Statuses => _statuses;

  /// <summary>The statuses shown while the category is open.</summary>
  public ObservableCollection<MetadataFilterOption> VisibleStatuses { get; } = [];

  /// <summary>What the category does as a whole; <see cref="FilterOptionState.Off"/> while its statuses are ticked or left out one by one.</summary>
  public FilterOptionState Whole { get; private set; }

  /// <summary><c>true</c> when the category is ticked as a whole.</summary>
  public bool IsWhole => Whole == FilterOptionState.Picked;

  /// <summary><c>true</c> when the category, or a status of it, is ticked or left out.</summary>
  public bool IsSet => Whole != FilterOptionState.Off || _statuses.Any(s => s.IsSet);

  /// <summary><c>true</c> when ticked as a whole, <c>false</c> with nothing ticked or left out as a whole, <c>null</c> with some statuses ticked or left out.</summary>
  public bool? IsChecked => IsWhole ? true : IsSet && !IsExcluded ? null : false;

  /// <inheritdoc />
  public bool IsExcluded => Whole == FilterOptionState.LeftOut;

  /// <inheritdoc />
  public string ExcludeText => FilterWords.ExcludeText(IsExcluded);

  /// <inheritdoc />
  public string ExcludeName => FilterWords.ExcludeName(Label, IsExcluded);

  /// <inheritdoc />
  public override string AccessibleLabel => IsExcluded ? FilterWords.LeftOutLabel(Label) : base.AccessibleLabel;

  ICommand IFilterRow.ToggleCommand => ToggleCommand;

  ICommand IFilterRow.ToggleExcludedCommand => ToggleExcludedCommand;

  /// <summary><c>false</c> for a category without statuses, which has nothing to open.</summary>
  [ObservableProperty]
  public partial bool CanExpand { get; private set; }

  /// <summary><c>true</c> while its statuses show.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ExpandName))]
  public partial bool IsExpanded { get; set; }

  /// <summary>The expander's accessible name and tooltip.</summary>
  public string ExpandName => (IsExpanded ? "Hide the statuses of " : "Show the statuses of ") + Label;

  /// <summary>Replaces the statuses, keeping what was ticked; <see cref="Changed"/> isn't raised.</summary>
  /// <param name="statuses">The category's statuses, archived ones included.</param>
  /// <param name="states">The ids ticked or left out before, in any category.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public void SetStatuses(IReadOnlyList<MetadataFilterOption> statuses, IReadOnlyDictionary<Guid, FilterOptionState> states)
  {
    ArgumentNullException.ThrowIfNull(statuses);
    ArgumentNullException.ThrowIfNull(states);
    foreach (MetadataFilterOption old in _statuses)
    {
      old.PropertyChanged -= OnStatusChanged;
    }

    _statuses = statuses;
    foreach (MetadataFilterOption status in statuses)
    {
      status.State = Whole != FilterOptionState.Off ? Whole : states.GetValueOrDefault(status.Id.GetValueOrDefault());
      status.PropertyChanged += OnStatusChanged;
    }

    NotifyState();
  }

  /// <summary>Turns the category and its statuses off without raising <see cref="Changed"/>.</summary>
  public void Clear() => SetAll(FilterOptionState.Off);

  /// <summary>Shows a count, or none while the category is left out or waits for the next one.</summary>
  /// <param name="count">The count, or <c>null</c> without an answer.</param>
  public void ShowCount(long? count) => Count = IsExcluded || AwaitsCount ? null : count;

  private bool AwaitsCount => _statuses.Count > 0 && _statuses.All(s => s.AwaitsCount);

  // The check box was clicked: ticks the category as a whole, or turns everything off when it was whole or any status is left out.
  [RelayCommand]
  private void Toggle()
  {
    SetAll(IsWhole || IsExcluded || _statuses.Any(s => s.IsExcluded) ? FilterOptionState.Off : FilterOptionState.Picked);
    Changed?.Invoke(this, EventArgs.Empty);
  }

  [RelayCommand]
  private void ToggleExcluded()
  {
    SetAll(IsExcluded ? FilterOptionState.Off : FilterOptionState.LeftOut);
    Changed?.Invoke(this, EventArgs.Empty);
  }

  /// <summary>Shows the statuses that apply.</summary>
  /// <param name="visible">The statuses to show, in order.</param>
  /// <exception cref="ArgumentNullException"><paramref name="visible"/> is null.</exception>
  public void Show(IReadOnlyList<MetadataFilterOption> visible)
  {
    ArgumentNullException.ThrowIfNull(visible);
    FilterRows.Replace(VisibleStatuses, visible);
    CanExpand = visible.Count > 0;
  }

  private void SetAll(FilterOptionState state)
  {
    _changing = true;
    try
    {
      Whole = state;
      foreach (MetadataFilterOption status in _statuses)
      {
        status.State = state;
      }
    }
    finally
    {
      _changing = false;
    }

    NotifyState();
  }

  private void NotifyState()
  {
    if (IsExcluded || AwaitsCount)
    {
      Count = null;
    }

    OnPropertyChanged(nameof(IsChecked));
    OnPropertyChanged(nameof(IsExcluded));
    OnPropertyChanged(nameof(ExcludeText));
    OnPropertyChanged(nameof(ExcludeName));
    OnPropertyChanged(nameof(AccessibleLabel));
  }

  // Ticking (or leaving out) the last status makes the category whole; changing one of a whole category keeps the others. A category's only
  // status stays itself: someone who ticked or clicked "Approved" didn't ask for every status of "Done" added later.
  private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(MetadataFilterOption.State) || _changing)
    {
      return;
    }

    FilterOptionState first = _statuses[0].State;
    Whole = _statuses.Count > 1 && _statuses.All(s => s.State == first) ? first : FilterOptionState.Off;
    NotifyState();
    Changed?.Invoke(this, EventArgs.Empty);
  }
}