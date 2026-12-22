using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search's filter panel: file name, author, document numbers, file types, the upload preset or
/// range, and the creation range. The filters are sent when the search runs, through
/// <see cref="TryBuild"/>. File types, the upload preset and the dates apply at once
/// (<see cref="AppliesAtOnceChanged"/>); the text boxes apply on Enter or when they lose focus
/// (<see cref="HasPendingTextChanges"/>).
/// </summary>
public sealed partial class SearchFiltersViewModel : ObservableObject
{
  /// <summary>The most document numbers one search may filter by (the API's limit per list).</summary>
  public const int MaxDocumentNumbers = 20;

  /// <summary>The error for a document number that isn't a whole number above 0.</summary>
  public const string DocumentNumberError = "Document numbers must be whole numbers above 0, separated by commas.";

  /// <summary>The error for more than <see cref="MaxDocumentNumbers"/> document numbers.</summary>
  public const string TooManyDocumentNumbersError = "Enter at most 20 document numbers.";

  /// <summary>The error for an upload 'from' date after its 'to' date.</summary>
  public const string UploadedRangeError = "The upload 'from' date is after the 'to' date.";

  /// <summary>The error for a creation 'from' date after its 'to' date.</summary>
  public const string CreatedRangeError = "The creation 'from' date is after the 'to' date.";

  private static readonly char[] NumberSeparators = [',', ' ', '\t', '\r', '\n'];

  // True while a preset is being set, so clearing the hand-entered dates doesn't clear the preset.
  private bool _settingPreset;

  public SearchFiltersViewModel()
  {
    FileTypes = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    foreach (SearchFileTypeOption option in FileTypes)
    {
      option.PropertyChanged += OnFileTypeChanged;
    }
  }

  /// <summary>
  /// Raised when a filter that applies at once changed: a file type, the upload preset or a date.
  /// </summary>
  public event EventHandler? AppliesAtOnceChanged;

  /// <summary><c>true</c> while the filter panel is shown (the default). Hiding it keeps the filters.</summary>
  [ObservableProperty]
  public partial bool IsOpen { get; set; } = true;

  /// <summary>
  /// <c>true</c> when the file name, author or document number text changed since the filters were
  /// last sent (<see cref="MarkApplied"/>).
  /// </summary>
  public bool HasPendingTextChanges { get; private set; }

  /// <summary>The upload preset, or <see cref="UploadedPreset.None"/> for the hand-entered range.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  [NotifyPropertyChangedFor(nameof(IsUploadedToday), nameof(IsUploadedLast7Days), nameof(IsUploadedLast30Days), nameof(IsUploadedThisYear))]
  public partial UploadedPreset UploadedPreset { get; private set; }

  /// <summary><c>true</c> while the upload range's date pickers are shown.</summary>
  [ObservableProperty]
  public partial bool IsUploadedRangeOpen { get; set; }

  /// <summary>The "Today" chip; setting it selects or clears that preset.</summary>
  public bool IsUploadedToday
  {
    get => UploadedPreset == UploadedPreset.Today;
    set => TogglePreset(UploadedPreset.Today, value);
  }

  /// <summary>The "7 days" chip; setting it selects or clears that preset.</summary>
  public bool IsUploadedLast7Days
  {
    get => UploadedPreset == UploadedPreset.Last7Days;
    set => TogglePreset(UploadedPreset.Last7Days, value);
  }

  /// <summary>The "30 days" chip; setting it selects or clears that preset.</summary>
  public bool IsUploadedLast30Days
  {
    get => UploadedPreset == UploadedPreset.Last30Days;
    set => TogglePreset(UploadedPreset.Last30Days, value);
  }

  /// <summary>The "This year" chip; setting it selects or clears that preset.</summary>
  public bool IsUploadedThisYear
  {
    get => UploadedPreset == UploadedPreset.ThisYear;
    set => TogglePreset(UploadedPreset.ThisYear, value);
  }

  /// <summary>Words that must all occur in the file name; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? FileName { get; set; }

  /// <summary>Words that must all occur in the file's author; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? Author { get; set; }

  /// <summary>Document numbers separated by commas or spaces; blank for none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial string? DocumentNumbers { get; set; }

  /// <summary>The first upload day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? UploadedFrom { get; set; }

  /// <summary>The last upload day, or <c>null</c>. Only the date part counts.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? UploadedTo { get; set; }

  /// <summary>The first day the file may have been created on, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? CreatedFrom { get; set; }

  /// <summary>The last day the file may have been created on, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial DateTime? CreatedTo { get; set; }

  /// <summary>One check box per file type (<see cref="SearchFileTypes.All"/>).</summary>
  public IReadOnlyList<SearchFileTypeOption> FileTypes { get; }

  /// <summary>
  /// How many filters are set. The file types count as one filter, and so does each date range.
  /// </summary>
  public int ActiveCount =>
    Count(!string.IsNullOrWhiteSpace(FileName))
    + Count(!string.IsNullOrWhiteSpace(Author))
    + Count(!string.IsNullOrWhiteSpace(DocumentNumbers))
    + Count(FileTypes.Any(t => t.IsSelected))
    + Count(UploadedPreset != UploadedPreset.None || UploadedFrom is not null || UploadedTo is not null)
    + Count(CreatedFrom is not null || CreatedTo is not null);

  /// <summary><c>true</c> when at least one filter is set.</summary>
  public bool HasActiveFilters => ActiveCount > 0;

  /// <summary>The filter button's text: "Filters", or "Filters (2)" when two are set.</summary>
  public string Label =>
    ActiveCount == 0 ? "Filters" : string.Format(CultureInfo.InvariantCulture, "Filters ({0})", ActiveCount);

  /// <summary>Empties every filter.</summary>
  public void Clear()
  {
    foreach (SearchFilterKind kind in Enum.GetValues<SearchFilterKind>())
    {
      Remove(kind);
    }
  }

  /// <summary>Empties one filter.</summary>
  /// <param name="kind">The filter to empty.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> isn't a known filter.</exception>
  public void Remove(SearchFilterKind kind)
  {
    switch (kind)
    {
      case SearchFilterKind.FileType:
        foreach (SearchFileTypeOption option in FileTypes)
        {
          option.IsSelected = false;
        }

        break;
      case SearchFilterKind.Uploaded:
        UploadedPreset = UploadedPreset.None;
        UploadedFrom = null;
        UploadedTo = null;
        break;
      case SearchFilterKind.Created:
        CreatedFrom = null;
        CreatedTo = null;
        break;
      case SearchFilterKind.DocumentNumber:
        DocumentNumbers = null;
        break;
      case SearchFilterKind.Author:
        Author = null;
        break;
      case SearchFilterKind.FileName:
        FileName = null;
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown filter.");
    }
  }

  /// <summary>Selects an upload preset, or clears it; either way the hand-entered upload dates are emptied.</summary>
  /// <param name="preset">The preset; <see cref="UploadedPreset.None"/> clears it.</param>
  public void SelectUploadedPreset(UploadedPreset preset)
  {
    if (preset == UploadedPreset)
    {
      return;
    }

    _settingPreset = true;
    try
    {
      UploadedFrom = null;
      UploadedTo = null;
      UploadedPreset = preset;
    }
    finally
    {
      _settingPreset = false;
    }

    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  /// <summary>Records that the current text filters were sent.</summary>
  public void MarkApplied() => HasPendingTextChanges = false;

  /// <summary>
  /// Returns the first upload day a preset allows: today, 6 days ago, 29 days ago, or the first of
  /// January; <c>null</c> for <see cref="UploadedPreset.None"/>.
  /// </summary>
  /// <param name="preset">The preset.</param>
  /// <param name="today">Today, in the user's time zone.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="preset"/> isn't a known preset.</exception>
  public static DateOnly? PresetStart(UploadedPreset preset, DateOnly today) => preset switch
  {
    UploadedPreset.None => null,
    UploadedPreset.Today => today,
    UploadedPreset.Last7Days => today.AddDays(-6),
    UploadedPreset.Last30Days => today.AddDays(-29),
    UploadedPreset.ThisYear => new DateOnly(today.Year, 1, 1),
    _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown preset."),
  };

  /// <summary>
  /// Builds the <see cref="SearchFilters"/> to send, or explains why the panel's values can't be sent.
  /// An upload preset becomes a range from <see cref="PresetStart"/> with no end.
  /// </summary>
  /// <param name="today">Today, in the user's time zone (for the upload preset).</param>
  /// <param name="filters">The filters; <see cref="SearchFilters.None"/> when none is set or on an error.</param>
  /// <param name="errorMessage">A sentence for the user when invalid, otherwise <c>null</c>.</param>
  /// <returns><c>true</c> when the filters are valid.</returns>
  public bool TryBuild(DateOnly today, out SearchFilters filters, out string? errorMessage)
  {
    filters = SearchFilters.None;
    if (!TryParseNumbers(DocumentNumbers, out IReadOnlyList<long> numbers, out errorMessage))
    {
      return false;
    }

    DateOnly? uploadedFrom = PresetStart(UploadedPreset, today) ?? ToDay(UploadedFrom);
    DateOnly? uploadedTo = UploadedPreset == UploadedPreset.None ? ToDay(UploadedTo) : null;
    if (uploadedFrom > uploadedTo)
    {
      errorMessage = UploadedRangeError;
      return false;
    }

    DateOnly? createdFrom = ToDay(CreatedFrom);
    DateOnly? createdTo = ToDay(CreatedTo);
    if (createdFrom > createdTo)
    {
      errorMessage = CreatedRangeError;
      return false;
    }

    if (ActiveCount == 0)
    {
      return true;
    }

    filters = new SearchFilters
    {
      DocumentNumbers = numbers,
      ContentTypes = FileTypes.Where(t => t.IsSelected).Select(t => t.FileType.ContentType).ToList(),
      FileName = Blank(FileName),
      Author = Blank(Author),
      UploadedFrom = uploadedFrom,
      UploadedTo = uploadedTo,
      CreatedFrom = createdFrom,
      CreatedTo = createdTo,
    };
    return true;
  }

  private static int Count(bool isSet) => isSet ? 1 : 0;

  private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

  private static DateOnly? ToDay(DateTime? value) => value is DateTime day ? DateOnly.FromDateTime(day) : null;

  private static bool TryParseNumbers(string? text, out IReadOnlyList<long> numbers, out string? errorMessage)
  {
    numbers = [];
    errorMessage = null;
    if (string.IsNullOrWhiteSpace(text))
    {
      return true;
    }

    string[] parts = text.Split(NumberSeparators, StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length > MaxDocumentNumbers)
    {
      errorMessage = TooManyDocumentNumbersError;
      return false;
    }

    List<long> parsed = new(parts.Length);
    foreach (string part in parts)
    {
      if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long number) || number < 1)
      {
        errorMessage = DocumentNumberError;
        return false;
      }

      parsed.Add(number);
    }

    numbers = parsed;
    return true;
  }

  partial void OnFileNameChanged(string? value) => HasPendingTextChanges = true;

  partial void OnAuthorChanged(string? value) => HasPendingTextChanges = true;

  partial void OnDocumentNumbersChanged(string? value) => HasPendingTextChanges = true;

  partial void OnUploadedFromChanged(DateTime? value) => OnUploadedDateChanged(value);

  partial void OnUploadedToChanged(DateTime? value) => OnUploadedDateChanged(value);

  partial void OnCreatedFromChanged(DateTime? value) => AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);

  partial void OnCreatedToChanged(DateTime? value) => AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);

  // A date entered by hand replaces the preset.
  private void OnUploadedDateChanged(DateTime? value)
  {
    if (_settingPreset)
    {
      return;
    }

    if (value is not null && UploadedPreset != UploadedPreset.None)
    {
      UploadedPreset = UploadedPreset.None;
    }

    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  private void TogglePreset(UploadedPreset preset, bool selected)
  {
    if (selected)
    {
      SelectUploadedPreset(preset);
    }
    else if (UploadedPreset == preset)
    {
      SelectUploadedPreset(UploadedPreset.None);
    }
  }

  private void OnFileTypeChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SearchFileTypeOption.IsSelected))
    {
      OnPropertyChanged(nameof(ActiveCount));
      OnPropertyChanged(nameof(Label));
      OnPropertyChanged(nameof(HasActiveFilters));
      AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
    }
  }
}