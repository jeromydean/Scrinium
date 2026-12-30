using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Assigned to filter (WORK-1): "Me" and "Unassigned", then the caller's groups, then the selected and the most frequent
/// other people and groups. Names come only from the facets answer and clicked values, never from a directory.
/// </summary>
public sealed partial class AssigneeFilterViewModel : ObservableObject
{
  /// <summary>What leaving out "Unassigned" means.</summary>
  public const string HasAssigneeText = "anyone";

  // Every option made so far, by principal id, so a selected one keeps its name when it drops out of the answer.
  private readonly Dictionary<string, AssigneeFilterOption> _options = new(StringComparer.Ordinal);
  private SearchFacets? _facets;
  private bool _isFindLoading;
  private bool _clearing;

  /// <summary>Creates the filter with "Unassigned" only.</summary>
  public AssigneeFilterViewModel()
  {
    Unassigned.PropertyChanged += OnOptionChanged;
    Find = new FilterFind("Find a person or group", OnFindChanged);
    Refresh();
  }

  /// <summary>Raised once per change of what is ticked.</summary>
  public event EventHandler? Changed;

  /// <summary>Raised when "Show more" was switched: the counts must be asked again with the new <see cref="Limit"/>.</summary>
  public event EventHandler? LimitChanged;

  /// <summary>The check boxes shown.</summary>
  public ObservableCollection<AssigneeFilterOption> Options { get; } = [];

  /// <summary>The "Unassigned" option.</summary>
  public AssigneeFilterOption Unassigned { get; } = new(null, AssigneeFilterOption.UnassignedLabel);

  /// <summary>The Find box over the names.</summary>
  public FilterFind Find { get; }

  /// <summary>Whether more than the most frequent names are listed.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(MoreText), nameof(IsMoreVisible), nameof(Limit))]
  public partial bool ShowAll { get; set; }

  /// <summary><c>true</c> when there are more names than shown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsMoreVisible))]
  public partial bool HasMore { get; private set; }

  /// <summary>The link under the list: "Show more", or "Show less" while more are shown.</summary>
  public string MoreText => ShowAll ? "Show less" : "Show more";

  /// <summary>Whether the link shows.</summary>
  public bool IsMoreVisible => ShowAll || HasMore;

  /// <summary>How many assignees the facets request asks for.</summary>
  public int Limit => FacetOptions.Limit(ShowAll);

  /// <summary>The ticked options: "Me", "Unassigned", then the names.</summary>
  public IReadOnlyList<AssigneeFilterOption> Selected =>
    [.. _options.Values.Append(Unassigned).Where(o => o.IsSelected).OrderBy(Rank).ThenBy(o => o.Name, StringComparer.CurrentCulture)];

  /// <summary>The left-out options (SEARCH-23), in the same order.</summary>
  public IReadOnlyList<AssigneeFilterOption> Excluded =>
    [.. _options.Values.Append(Unassigned).Where(o => o.IsExcluded).OrderBy(Rank).ThenBy(o => o.Name, StringComparer.CurrentCulture)];

  /// <summary>What is ticked and left out, in words (<see cref="FilterWords"/>).</summary>
  public IReadOnlyList<string> Words =>
    FilterWords.Of(Selected.Select(o => o.Label), Excluded.Where(o => o != Unassigned).Select(o => o.Label), Unassigned.IsExcluded ? HasAssigneeText : null);

  /// <summary><c>true</c> when something is ticked or left out.</summary>
  public bool IsSet => Unassigned.IsSet || _options.Values.Any(o => o.IsSet);

  /// <summary>Makes the caller's "Me" option, so it shows before the first counts arrive.</summary>
  /// <param name="principalId">The caller's principal id.</param>
  /// <param name="displayName">The caller's name.</param>
  /// <exception cref="ArgumentNullException"><paramref name="displayName"/> is null.</exception>
  public void SetCaller(Guid principalId, string displayName)
  {
    ArgumentNullException.ThrowIfNull(displayName);
    if (!_options.ContainsKey(principalId.ToString()))
    {
      AddOption(new AssigneeFilterOption(principalId.ToString(), displayName, isMe: true));
      Refresh();
    }
  }

  /// <summary>Ticks a person or group (a name was clicked somewhere) or leaves them out, making the option when no answer named them.</summary>
  /// <param name="principalId">The principal id.</param>
  /// <param name="name">The name.</param>
  /// <param name="isMe"><c>true</c> for the caller.</param>
  /// <param name="state">What the option does from now on.</param>
  /// <exception cref="ArgumentException"><paramref name="principalId"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void Add(string principalId, string name, bool isMe, FilterOptionState state = FilterOptionState.Picked)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
    ArgumentNullException.ThrowIfNull(name);
    if (!_options.TryGetValue(principalId, out AssigneeFilterOption? option))
    {
      option = AddOption(new AssigneeFilterOption(principalId, name, isMe));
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
      foreach (AssigneeFilterOption option in _options.Values.Append(Unassigned))
      {
        option.State = FilterOptionState.Off;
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
    _isFindLoading = false;
    foreach (AssigneeFilterOption option in _options.Values.Append(Unassigned))
    {
      option.StopAwaitingCount();
    }

    Refresh();
  }

  /// <summary>"Show more" / "Show less".</summary>
  [RelayCommand]
  private void ToggleShowAll() => ShowAll = !ShowAll;

  partial void OnShowAllChanged(bool value)
  {
    Refresh();
    LimitChanged?.Invoke(this, EventArgs.Empty);
  }

  private static int Rank(AssigneeFilterOption option) => option.IsMe ? 0 : option.PrincipalId is null ? 1 : option.IsMyGroup ? 2 : 3;

  private AssigneeFilterOption AddOption(AssigneeFilterOption option)
  {
    _options[option.PrincipalId ?? string.Empty] = option;
    option.PropertyChanged += OnOptionChanged;
    return option;
  }

  private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(AssigneeFilterOption.State) && !_clearing)
    {
      OnChanged();
    }
  }

  private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

  // A Find box looks through the whole list, so a list cut to the most frequent names asks for the rest first.
  private void OnFindChanged()
  {
    if (Find.IsActive && HasMore && !ShowAll)
    {
      _isFindLoading = true;
      ShowAll = true;
    }

    Refresh();
  }

  private void Refresh()
  {
    IReadOnlyList<FacetAssignee>? answer = _facets?.AssignedTo;
    foreach (AssigneeFilterOption option in _options.Values.Append(Unassigned))
    {
      option.ShowCount(answer is null ? null : 0);
    }

    foreach (FacetAssignee assignee in answer ?? [])
    {
      CountOne(assignee);
    }

    List<AssigneeFilterOption> ranked =
      [.. _options.Values.Where(o => Rank(o) == 3 && !o.IsKept && o.Count > 0).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture)];
    List<AssigneeFilterOption> rows =
    [
      .. _options.Values.Where(o => o.IsMe),
      Unassigned,
      .. _options.Values.Where(o => Rank(o) == 2 && (o.IsKept || o.Count > 0)).OrderBy(o => o.Name, StringComparer.CurrentCulture),
      .. _options.Values.Where(o => Rank(o) == 3 && o.IsKept).Concat(ranked.Take(Limit)).OrderByDescending(o => o.Count).ThenBy(o => o.Name, StringComparer.CurrentCulture),
    ];
    HasMore = !ShowAll && ranked.Count >= Limit;
    FilterRows.Replace(Options, Find.Apply(rows, o => o.Label, HasMore || rows.Count > FilterFind.MinEntries, ShowAll && ranked.Count >= FacetOptions.ShowAllLimit, _isFindLoading));
  }

  private void CountOne(FacetAssignee assignee)
  {
    if (string.IsNullOrEmpty(assignee.PrincipalId))
    {
      Unassigned.ShowCount(assignee.Count);
      return;
    }

    if (!_options.TryGetValue(assignee.PrincipalId, out AssigneeFilterOption? option))
    {
      option = AddOption(new AssigneeFilterOption(assignee.PrincipalId, assignee.DisplayName ?? string.Empty, assignee.IsMe, assignee.Kind == BundleAccessEntry.GroupKind, assignee.IsMyGroup));
    }
    else if (!string.IsNullOrWhiteSpace(assignee.DisplayName))
    {
      option.Name = assignee.DisplayName;
    }

    option.IsMyGroup = assignee.IsMyGroup;
    option.ShowCount(assignee.Count);
  }
}