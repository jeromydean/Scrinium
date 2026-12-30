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

  /// <summary>What leaving out "No status" means.</summary>
  public const string HasStatusText = "has a status";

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

  /// <summary><c>true</c> when something is ticked or left out.</summary>
  public bool IsSet => NoStatus.IsSet || _categories.Any(c => c.IsSet);

  /// <summary>The categories ticked as a whole, as the API names them.</summary>
  public IReadOnlyList<string> SelectedCategories => [.. _categories.Where(c => c.IsWhole).Select(c => c.Category)];

  /// <summary>The ticked statuses of the categories that aren't ticked as a whole.</summary>
  public IReadOnlyList<Guid> SelectedStatusIds => [.. SingleStatuses(FilterOptionState.Picked).Select(s => s.Id).OfType<Guid>()];

  /// <summary>The categories left out as a whole, as the API names them (SEARCH-23).</summary>
  public IReadOnlyList<string> ExcludedCategories => [.. _categories.Where(c => c.IsExcluded).Select(c => c.Category)];

  /// <summary>The left-out statuses of the categories that aren't left out as a whole.</summary>
  public IReadOnlyList<Guid> ExcludedStatusIds => [.. SingleStatuses(FilterOptionState.LeftOut).Select(s => s.Id).OfType<Guid>()];

  /// <summary>What is ticked, by name: whole categories by their own name, "No status" last.</summary>
  public IReadOnlyList<string> SelectedNames => [.. NamesOf(FilterOptionState.Picked), .. NoStatus.IsSelected ? new[] { NoStatusName } : []];

  /// <summary>What is ticked and left out, in words (<see cref="FilterWords"/>).</summary>
  public IReadOnlyList<string> Words => FilterWords.Of(SelectedNames, NamesOf(FilterOptionState.LeftOut), NoStatus.IsExcluded ? HasStatusText : null);

  private IEnumerable<string> NamesOf(FilterOptionState state) =>
    _categories.SelectMany(c => c.Whole == state ? [c.Label] : c.Statuses.Where(s => s.State == state).Select(s => s.Name));

  private IEnumerable<MetadataFilterOption> SingleStatuses(FilterOptionState state) =>
    _categories.Where(c => c.Whole != state).SelectMany(c => c.Statuses).Where(s => s.State == state);

  /// <summary>Replaces the statuses, keeping what is ticked or left out. Such a status the list no longer has stays.</summary>
  /// <param name="statuses">Every status, archived ones included.</param>
  /// <exception cref="ArgumentNullException"><paramref name="statuses"/> is null.</exception>
  public void SetStatuses(IReadOnlyList<StatusSummary> statuses)
  {
    ArgumentNullException.ThrowIfNull(statuses);
    Dictionary<Guid, FilterOptionState> states = StatesOf(_categories.Where(c => c.Whole == FilterOptionState.Off).SelectMany(c => c.Statuses));
    HashSet<Guid> known = statuses.Select(s => s.Id).ToHashSet();
    foreach (StatusCategoryOption category in _categories)
    {
      IEnumerable<MetadataFilterOption> gone = category.Whole != FilterOptionState.Off ? [] : category.Statuses.Where(s => s.IsSet && s.Id is Guid id && !known.Contains(id));
      category.SetStatuses(
        [.. statuses.Where(s => s.Category == category.Category).Select(s => new MetadataFilterOption(s.Id, s.Name, s.Archived)).Concat(gone)],
        states);
    }

    Refresh();
  }

  private static Dictionary<Guid, FilterOptionState> StatesOf(IEnumerable<MetadataFilterOption> statuses) =>
    statuses.Where(s => s.IsSet && s.Id is not null).GroupBy(s => s.Id.GetValueOrDefault()).ToDictionary(g => g.Key, g => g.First().State);

  /// <summary>Ticks one status (it was clicked somewhere) or leaves it out, adding it when the list doesn't have it yet.</summary>
  /// <param name="statusId">The status.</param>
  /// <param name="name">Its name.</param>
  /// <param name="category">Its category, used when the list doesn't have it.</param>
  /// <param name="state">What it does from now on.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void Add(Guid statusId, string name, string? category, FilterOptionState state = FilterOptionState.Picked)
  {
    ArgumentNullException.ThrowIfNull(name);
    MetadataFilterOption? option = _categories.SelectMany(c => c.Statuses).FirstOrDefault(s => s.Id == statusId);
    if (option is null)
    {
      StatusCategoryOption owner = _categories.FirstOrDefault(c => c.Category == category) ?? _categories[0];
      option = new MetadataFilterOption(statusId, name, isArchived: false);
      owner.SetStatuses([.. owner.Statuses, option], StatesOf(owner.Statuses));
    }

    option.State = state;
    Refresh();
  }

  /// <summary>Turns everything off; raises <see cref="Changed"/> when something was set.</summary>
  public void Clear()
  {
    if (!IsSet)
    {
      return;
    }

    _clearing = true;
    try
    {
      NoStatus.State = FilterOptionState.Off;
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
    foreach (MetadataFilterOption option in _categories.SelectMany(c => c.Statuses).Append(NoStatus))
    {
      option.StopAwaitingCount();
    }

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
    if (e.PropertyName == nameof(MetadataFilterOption.State) && !_clearing)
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
    NoStatus.ShowCount(_facets?.Statuses is { } all ? all.Where(s => s.Id is null).Sum(s => s.Count) : null);
    int listed = 0;
    List<(StatusCategoryOption Category, IReadOnlyList<MetadataFilterOption> Statuses)> shown = [];
    foreach (StatusCategoryOption category in _categories)
    {
      category.ShowCount(_facets?.StatusCategories is { } categories ? categories.FirstOrDefault(c => c.Category == category.Category)?.Count ?? 0 : null);
      foreach (MetadataFilterOption status in category.Statuses)
      {
        status.ShowCount(counts is null ? null : counts.GetValueOrDefault(status.Id.GetValueOrDefault()));
      }

      // An archived status of a category ticked or left out as a whole isn't listed: the category already covers it.
      List<MetadataFilterOption> statuses = category.Statuses.Where(s => !s.IsArchived || _showArchived || (s.IsSet && category.Whole == FilterOptionState.Off)).ToList();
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