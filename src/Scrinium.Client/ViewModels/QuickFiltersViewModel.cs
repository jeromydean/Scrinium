using System.ComponentModel;
using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The quick filter row above the results (UI-46): Type, Tags, Date and Uploaded by. It has no filters of its own; it shows
/// and opens the ones of <see cref="SearchFiltersViewModel"/>, which the filter overlay changes too. One list is open at a time.
/// </summary>
public sealed class QuickFiltersViewModel
{
  private readonly SearchFiltersViewModel _filters;

  /// <summary>Creates the row over <paramref name="filters"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="filters"/> is null.</exception>
  public QuickFiltersViewModel(SearchFiltersViewModel filters)
  {
    ArgumentNullException.ThrowIfNull(filters);
    _filters = filters;
    Buttons = [Type, Tags, Date, UploadedBy];
    foreach (QuickFilterViewModel button in Buttons)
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

  /// <summary>The tags button.</summary>
  public QuickFilterViewModel Tags { get; } = new(SearchFilterKind.Tag, "Tags");

  /// <summary>The upload date button.</summary>
  public QuickFilterViewModel Date { get; } = new(SearchFilterKind.Uploaded, "Date");

  /// <summary>The uploader button.</summary>
  public QuickFilterViewModel UploadedBy { get; } = new(SearchFilterKind.UploadedBy, "Uploaded by");

  /// <summary>The buttons in the row's order; the last ones give way first.</summary>
  public IReadOnlyList<QuickFilterViewModel> Buttons { get; }

  /// <summary>Whether a shown button already says what this filter is set to, so it needs no chip.</summary>
  public bool Shows(SearchFilterKind kind) => Buttons.Any(b => b.Kind == kind && b.IsShown);

  /// <summary>Sets how many buttons fit the row (set by the view). A list whose button went is closed.</summary>
  /// <param name="count">How many of <see cref="Buttons"/>, from the first.</param>
  public void SetShownCount(int count)
  {
    bool changed = false;
    for (int i = 0; i < Buttons.Count; i++)
    {
      bool shown = i < count;
      changed |= Buttons[i].IsShown != shown;
      Buttons[i].IsShown = shown;
      if (!shown)
      {
        Buttons[i].Panel.Dismiss();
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
    foreach (QuickFilterViewModel button in Buttons)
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
    foreach (QuickFilterViewModel other in Buttons.Where(b => b != button))
    {
      other.Panel.Dismiss();
    }

    Opened?.Invoke(this, EventArgs.Empty);
  }

  private void Refresh()
  {
    Type.Selection = Describe(_filters.SelectedDocumentTypes.Select(o => o.Name).ToList());
    Tags.Selection = Describe(_filters.SelectedTags.Select(o => o.Name).ToList());
    Date.Selection = SearchFilterChips.DescribeUploaded(_filters);
    UploadedBy.Selection = Describe(_filters.SelectedUploaders.Select(o => o.Label).ToList());
  }

  // One name in full, several as their number.
  private static string? Describe(List<string> names) => names.Count switch
  {
    0 => null,
    1 => names[0],
    _ => names.Count.ToString(CultureInfo.CurrentCulture),
  };
}