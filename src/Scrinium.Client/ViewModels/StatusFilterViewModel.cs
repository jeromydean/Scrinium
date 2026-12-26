using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>The Status filter (WORK-1): the four categories, each opening to its statuses, then "No status".</summary>
public sealed partial class StatusFilterViewModel : ObservableObject
{
  /// <summary>The label of the option for documents without a status.</summary>
  public const string NoStatusName = "No status";

  private readonly List<StatusCategoryOption> _categories;

  // The categories Find opened, to close again when its text is gone.
  private readonly HashSet<StatusCategoryOption> _openedByFind = [];
  private SearchFacets? _facets;
  private bool _showArchived;
  private bool _clearing;

  /// <summary>Creates the filter with the categories and no statuses.</summary>
  public StatusFilterViewModel()
  {
    _categories = StatusCategories.All.Select(c => new StatusCategoryOption(c)).ToList();
    foreach (StatusCategoryOption category in _categories)
    {
      category.Changed += (_, _) => OnChanged();
    }

    NoStatus.PropertyChanged += OnNoStatusChanged;
    Find = new FilterFind("Find a status", Refresh);
    Refresh();
  }

  /// <summary>Raised once per change of what is ticked.</summary>
  public event EventHandler? Changed;

  /// <summary>The categories shown: all four, or while Find has a text those with a match.</summary>
  public ObservableCollection<StatusCategoryOption> Categories { get; } = [];

  /// <summary>The "No status" check box.</summary>
  public MetadataFilterOption NoStatus { get; } = new(null, NoStatusName, isArchived: false);

  /// <summary>Whether "No status" is shown (not while Find's text doesn't match it).</summary>
  [ObservableProperty]
  public partial bool IsNoStatusVisible { get; private set; } = true;

  /// <summary>The Find box over the statuses.</summary>
  public FilterFind Find { get; }

  /// <summary><c>true</c> when something is ticked.</summary>
  public bool IsSet => NoStatus.IsSelected || _categories.Any(c => c.IsChecked != false);

  /// <summary>The categories ticked as a whole, as the API names them.</summary>
  public IReadOnlyList<string> SelectedCategories => [.. _categories.Where(c => c.IsWhole).Select(c => c.Category)];

  /// <summary>The ticked statuses of the categories that aren't ticked as a whole.</summary>
  public IReadOnlyList<Guid> SelectedStatusIds => [.. SingleStatuses.Select(s => s.Id).OfType<Guid>()];

  /// <summary>What is ticked, by name: whole categories by their own name, "No status" last.</summary>
  public IReadOnlyList<string> SelectedNames =>
  [
    .. _categories.SelectMany(c => c.IsWhole ? [c.Label] : c.Statuses.Where(s => s.IsSelected).Select(s => s.Name)),
    .. NoStatus.IsSelected ? new[] { NoStatusName } : [],
  ];

  private IEnumerable<MetadataFilterOption> SingleStatuses => _categories.Where(c => !c.IsWhole).SelectMany(c => c.Statuses).Where(s => s.IsSelected);

  /// <summary>Replaces the statuses, keeping what is ticked. A ticked status the list no longer has stays.</summary>
  /// <param name="statuses">Every status, archived ones included.</param>
  /// <exception cref="ArgumentNullException"><paramref name="statuses"/> is null.</exception>
  public void SetStatuses(IReadOnlyList<StatusSummary> statuses)
  {
    ArgumentNullException.ThrowIfNull(statuses);
    HashSet<Guid> selected = SingleStatuses.Select(s => s.Id).OfType<Guid>().ToHashSet();
    HashSet<Guid> known = statuses.Select(s => s.Id).ToHashSet();
    foreach (StatusCategoryOption category in _categories)
    {
      IEnumerable<MetadataFilterOption> gone = category.IsWhole ? [] : category.Statuses.Where(s => s.IsSelected && s.Id is Guid id && !known.Contains(id));
      category.SetStatuses(
        [.. statuses.Where(s => s.Category == category.Category).Select(s => new MetadataFilterOption(s.Id, s.Name, s.Archived)).Concat(gone)],
        selected);
    }

    Refresh();
  }

  /// <summary>Ticks one status (it was clicked somewhere), adding it when the list doesn't have it yet.</summary>
  /// <param name="statusId">The status.</param>
  /// <param name="name">Its name.</param>
  /// <param name="category">Its category, used when the list doesn't have it.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void Add(Guid statusId, string name, string? category)
  {
    ArgumentNullException.ThrowIfNull(name);
    MetadataFilterOption? option = _categories.SelectMany(c => c.Statuses).FirstOrDefault(s => s.Id == statusId);
    if (option is null)
    {
      StatusCategoryOption owner = _categories.FirstOrDefault(c => c.Category == category) ?? _categories[0];
      option = new MetadataFilterOption(statusId, name, isArchived: false);
      owner.SetStatuses([.. owner.Statuses, option], owner.Statuses.Where(s => s.IsSelected).Select(s => s.Id).OfType<Guid>().ToHashSet());
    }

    option.IsSelected = true;
    Refresh();
  }

  /// <summary>Unticks everything; raises <see cref="Changed"/> when something was ticked.</summary>
  public void Clear()
  {
    if (!IsSet)
    {
      return;
    }

    _clearing = true;
    try
    {
      NoStatus.IsSelected = false;
      foreach (StatusCategoryOption category in _categories)
      {
        category.Clear();
      }
    }
    finally
    {
      _clearing = false;
    }

    OnChanged();
  }

  /// <summary>Shows the counts beside the options, or none without an answer.</summary>
  /// <param name="facets">The facets answer, or <c>null</c>.</param>
  public void ApplyCounts(SearchFacets? facets)
  {
    _facets = facets;
    Refresh();
  }

  /// <summary>Lists archived statuses too, or only the ticked ones.</summary>
  public void ShowArchived(bool show)
  {
    _showArchived = show;
    Refresh();
  }

  private void OnNoStatusChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(MetadataFilterOption.IsSelected) && !_clearing)
    {
      OnChanged();
    }
  }

  private void OnChanged()
  {
    Refresh();
    Changed?.Invoke(this, EventArgs.Empty);
  }

  private void Refresh()
  {
    Dictionary<Guid, long>? counts = _facets?.Statuses?.Where(s => s.Id is not null).GroupBy(s => s.Id.GetValueOrDefault()).ToDictionary(g => g.Key, g => g.Sum(s => s.Count));
    NoStatus.Count = _facets?.Statuses is { } all ? all.Where(s => s.Id is null).Sum(s => s.Count) : null;
    int listed = 0;
    List<(StatusCategoryOption Category, IReadOnlyList<MetadataFilterOption> Statuses)> shown = [];
    foreach (StatusCategoryOption category in _categories)
    {
      category.Count = _facets?.StatusCategories is { } categories ? categories.FirstOrDefault(c => c.Category == category.Category)?.Count ?? 0 : null;
      foreach (MetadataFilterOption status in category.Statuses)
      {
        status.Count = counts is null ? null : counts.GetValueOrDefault(status.Id.GetValueOrDefault());
      }

      // An archived status of a category ticked as a whole isn't listed: the category already covers it.
      List<MetadataFilterOption> statuses = category.Statuses.Where(s => !s.IsArchived || _showArchived || (s.IsSelected && !category.IsWhole)).ToList();
      listed += statuses.Count;
      shown.Add((category, statuses));
    }

    // Find looks at the statuses and "No status"; its box shows by the number of statuses.
    List<MetadataFilterOption> rows = [.. shown.SelectMany(s => s.Statuses), NoStatus];
    HashSet<MetadataFilterOption> found = [.. Find.Apply(rows, s => s.Name, listed > FilterFind.MinEntries)];
    foreach ((StatusCategoryOption category, IReadOnlyList<MetadataFilterOption> statuses) in shown)
    {
      category.Show([.. statuses.Where(found.Contains)]);
      if (Find.IsActive && category.CanExpand && !category.IsExpanded)
      {
        category.IsExpanded = true;
        _openedByFind.Add(category);
      }
      else if (!Find.IsActive && _openedByFind.Remove(category))
      {
        category.IsExpanded = false;
      }
    }

    IsNoStatusVisible = found.Contains(NoStatus);
    FilterRows.Replace(Categories, _categories.Where(c => !Find.IsActive || c.CanExpand));
  }
}