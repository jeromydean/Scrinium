using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The quick filter row above the results (UI-46): Type, Status, Assigned to, Tags, Date and Uploaded by. Status and Assigned to are
/// left out while nothing uses them, and Date offers only the dates in use (WORK-1). It has no filters of its own; it shows
/// and opens the ones of <see cref="SearchFiltersViewModel"/>, which the filter overlay changes too. One list is open at a time.
/// </summary>
public sealed partial class QuickFiltersViewModel : ObservableObject
{
  private readonly DateFilterChoice[] _allDates;

  // How many buttons fit the row, as the view last said.
  private int _shownCount = int.MaxValue;
  private readonly SearchFiltersViewModel _filters;

  /// <summary>Creates the row over <paramref name="filters"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public QuickFiltersViewModel(SearchFiltersViewModel filters)
  {
    ArgumentNullException.ThrowIfNull(filters);
    _filters = filters;
    AllButtons = [Type, Status, AssignedTo, Tags, Date, UploadedBy];
    _allDates =
    [
      new DateFilterChoice(SearchFilterKind.Uploaded, "Uploaded"),
      .. filters.DayFilters.Select(d => new DateFilterChoice(d.Kind, d.Name)),
    ];
    foreach (QuickFilterViewModel button in AllButtons)
    {
      button.Panel.PropertyChanged += (_, e) => OnPanelChanged(button, e);
    }

    filters.Panel.PropertyChanged += (_, _) =>
    {
      if (filters.Panel.IsOpen)
      {
        Close();
      }
    };
    filters.PropertyChanged += (_, _) => Refresh();
    Refresh();
  }

  /// <summary>Raised when buttons no longer fit the row, or fit again.</summary>
  public event EventHandler? ShownChanged;

  /// <summary>Raised when a list was opened.</summary>
  public event EventHandler? Opened;

  /// <summary>The document type button.</summary>
  public QuickFilterViewModel Type { get; } = new(SearchFilterKind.DocumentType, "Type");

  /// <summary>The status button (WORK-1).</summary>
  public QuickFilterViewModel Status { get; } = new(SearchFilterKind.Status, "Status");

  /// <summary>The assignee button (WORK-1).</summary>
  public QuickFilterViewModel AssignedTo { get; } = new(SearchFilterKind.AssignedTo, "Assigned to");

  /// <summary>The tags button.</summary>
  public QuickFilterViewModel Tags { get; } = new(SearchFilterKind.Tag, "Tags");

  /// <summary>The button of all four dates.</summary>
  public QuickFilterViewModel Date { get; } = new(SearchFilterKind.Uploaded, "Date", SearchFilterKind.DocumentDate, SearchFilterKind.Due, SearchFilterKind.Expires);

  /// <summary>The uploader button.</summary>
  public QuickFilterViewModel UploadedBy { get; } = new(SearchFilterKind.UploadedBy, "Uploaded by");

  /// <summary>Every button, in the row's order.</summary>
  public IReadOnlyList<QuickFilterViewModel> AllButtons { get; }

  /// <summary>The buttons of the filters that apply, in the row's order; the last ones give way first.</summary>
  public IReadOnlyList<QuickFilterViewModel> Buttons => [.. AllButtons.Where(b => b.IsAvailable)];

  /// <summary>The dates the Date list offers: Uploaded, and the others that a document uses or that are set (WORK-1).</summary>
  public ObservableCollection<DateFilterChoice> Dates { get; } = [];

  /// <summary><c>true</c> when there is more than one date to choose from.</summary>
  [ObservableProperty]
  public partial bool HasDates { get; private set; }

  /// <summary>The date whose choices the Date list shows.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsUploadedDate), nameof(SelectedDay))]
  public partial SearchFilterKind SelectedDate { get; private set; } = SearchFilterKind.Uploaded;

  /// <summary><c>true</c> while the Date list shows the upload date.</summary>
  public bool IsUploadedDate => SelectedDate == SearchFilterKind.Uploaded;

  /// <summary>The day filter the Date list shows, or <c>null</c> for the upload date.</summary>
  public DayFilterViewModel? SelectedDay => _filters.DayFilters.FirstOrDefault(d => d.Kind == SelectedDate);

  /// <summary>Shows another date's choices in the Date list.</summary>
  [RelayCommand]
  private void SelectDate(DateFilterChoice? date)
  {
    if (date is not null)
    {
      SelectedDate = date.Kind;
      MarkSelectedDate();
    }
  }

  /// <summary>Whether a shown button already says what this filter is set to, so it needs no chip.</summary>
  public bool Shows(SearchFilterKind kind) => Buttons.Any(b => b.Kinds.Contains(kind) && b.IsShown);

  /// <summary>Sets how many buttons fit the row (set by the view). A list whose button went is closed.</summary>
  /// <param name="count">How many of <see cref="Buttons"/>, from the first.</param>
  public void SetShownCount(int count)
  {
    _shownCount = count;
    bool changed = false;
    IReadOnlyList<QuickFilterViewModel> buttons = Buttons;
    for (int i = 0; i < buttons.Count; i++)
    {
      bool shown = i < count;
      changed |= buttons[i].IsShown != shown;
      buttons[i].IsShown = shown;
      if (!shown)
      {
        buttons[i].Panel.Dismiss();
      }
    }

    if (changed)
    {
      ShownChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  /// <summary>Closes the open list.</summary>
  /// <returns><c>true</c> when one was open.</returns>
  public bool Close()
  {
    bool closed = false;
    foreach (QuickFilterViewModel button in AllButtons)
    {
      closed |= button.Panel.Dismiss();
    }

    return closed;
  }

  private void OnPanelChanged(QuickFilterViewModel button, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(SidePanelState.IsOpen))
    {
      return;
    }

    if (!button.Panel.IsOpen)
    {
      _filters.ClearFinds();
      return;
    }

    _filters.Panel.Dismiss();
    foreach (QuickFilterViewModel other in AllButtons.Where(b => b != button))
    {
      other.Panel.Dismiss();
    }

    if (button == Date)
    {
      OpenOnDateInUse();
    }

    Opened?.Invoke(this, EventArgs.Empty);
  }

  private void Refresh()
  {
    Type.Selection = Describe(_filters.SelectedDocumentTypes.Select(o => o.Name).ToList());
    Tags.Selection = Describe(_filters.SelectedTags.Select(o => o.Name).ToList());
    Status.Selection = Describe([.. _filters.Status.SelectedNames]);
    AssignedTo.Selection = Describe([.. _filters.AssignedTo.Selected.Select(o => o.Label)]);
    RefreshDate();
    UploadedBy.Selection = Describe(_filters.SelectedUploaders.Select(o => o.Label).ToList());
    RefreshAvailable();
  }

  // The Date button names the one date in use, or says how many are.
  private void RefreshDate()
  {
    List<(string Name, string Description)> set = [];
    if (SearchFilterChips.DescribeUploadedShort(_filters) is string uploaded)
    {
      set.Add(("Uploaded", uploaded));
    }

    set.AddRange(_filters.DayFilters.Where(d => d.IsSet).Select(d => (d.Name, d.Description ?? string.Empty)));
    Date.SelectionName = set.Count == 1 ? set[0].Name : null;
    Date.Selection = set.Count == 1 ? set[0].Description : Describe([.. set.Select(s => s.Name)]);
    foreach (DateFilterChoice date in _allDates)
    {
      date.IsSet = IsDateSet(date.Kind);
    }

    FilterRows.Replace(Dates, _allDates.Where(d => _filters.IsVisible(d.Kind)));
    HasDates = Dates.Count > 1;
    if (!Dates.Any(d => d.Kind == SelectedDate))
    {
      SelectedDate = SearchFilterKind.Uploaded;
    }

    MarkSelectedDate();
  }

  private void RefreshAvailable()
  {
    bool changed = false;
    foreach (QuickFilterViewModel button in AllButtons)
    {
      bool available = _filters.IsVisible(button.Kind);
      changed |= button.IsAvailable != available;
      button.IsAvailable = available;
      if (!available)
      {
        button.Panel.Dismiss();
      }
    }

    if (changed)
    {
      SetShownCount(_shownCount);
      OnPropertyChanged(nameof(Buttons));
    }
  }

  private void OpenOnDateInUse()
  {
    if (!IsDateSet(SelectedDate))
    {
      SelectedDate = Dates.FirstOrDefault(d => d.IsSet)?.Kind ?? SearchFilterKind.Uploaded;
      MarkSelectedDate();
    }
  }

  private bool IsDateSet(SearchFilterKind kind) => kind == SearchFilterKind.Uploaded
    ? SearchFilterChips.DescribeUploaded(_filters) is not null
    : _filters.DayFilters.Any(d => d.Kind == kind && d.IsSet);

  private void MarkSelectedDate()
  {
    foreach (DateFilterChoice date in _allDates)
    {
      date.IsSelected = date.Kind == SelectedDate;
    }
  }

  // One name in full, several as their number.
  private static string? Describe(List<string> names) => names.Count switch
  {
    0 => null,
    1 => names[0],
    _ => names.Count.ToString(CultureInfo.CurrentCulture),
  };
}