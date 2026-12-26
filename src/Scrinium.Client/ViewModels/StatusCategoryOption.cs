using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One status category of the filters (WORK-1), e.g. "In progress": a three-state check box over its statuses, which show when
/// it is opened. A category ticked as a whole is sent as the category, so it also covers statuses added later.
/// </summary>
public sealed partial class StatusCategoryOption : CountedFilterOption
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

  /// <summary><c>true</c> when the category is ticked as a whole.</summary>
  public bool IsWhole { get; private set; }

  /// <summary><c>true</c> when ticked as a whole, <c>false</c> with nothing ticked, <c>null</c> with some statuses ticked.</summary>
  public bool? IsChecked => IsWhole ? true : _statuses.Any(s => s.IsSelected) ? null : false;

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
  /// <param name="selected">The ids ticked before, in any category.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public void SetStatuses(IReadOnlyList<MetadataFilterOption> statuses, IReadOnlySet<Guid> selected)
  {
    ArgumentNullException.ThrowIfNull(statuses);
    ArgumentNullException.ThrowIfNull(selected);
    foreach (MetadataFilterOption old in _statuses)
    {
      old.PropertyChanged -= OnStatusChanged;
    }

    _statuses = statuses;
    foreach (MetadataFilterOption status in statuses)
    {
      status.IsSelected = IsWhole || (status.Id is Guid id && selected.Contains(id));
      status.PropertyChanged += OnStatusChanged;
    }

    OnPropertyChanged(nameof(IsChecked));
  }

  /// <summary>Unticks the category and its statuses without raising <see cref="Changed"/>.</summary>
  public void Clear() => SetAll(false);

  /// <summary>The category's check box was clicked: ticks it as a whole, or unticks everything when it was whole.</summary>
  [RelayCommand]
  private void Toggle()
  {
    SetAll(!IsWhole);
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

  private void SetAll(bool selected)
  {
    _changing = true;
    try
    {
      IsWhole = selected;
      foreach (MetadataFilterOption status in _statuses)
      {
        status.IsSelected = selected;
      }
    }
    finally
    {
      _changing = false;
    }

    OnPropertyChanged(nameof(IsChecked));
  }

  // Ticking the last status makes the category whole; unticking one of a whole category keeps the others. A category's only
  // status stays itself: someone who ticked or clicked "Approved" didn't ask for every status of "Done" added later.
  private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(MetadataFilterOption.IsSelected) || _changing)
    {
      return;
    }

    IsWhole = _statuses.Count > 1 && _statuses.All(s => s.IsSelected);
    OnPropertyChanged(nameof(IsChecked));
    Changed?.Invoke(this, EventArgs.Empty);
  }
}