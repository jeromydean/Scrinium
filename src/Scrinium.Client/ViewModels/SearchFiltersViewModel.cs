using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search's filter panel: file name, author, document numbers, file types, the upload preset or
/// range, the creation range, and POC-5's document types and tags (<see cref="SetLists"/>). The filters are sent when the search runs, through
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

  /// <summary>The name of the "No type" option.</summary>
  public const string NoTypeName = "No type";

  /// <summary>The panel's text when there are no tags yet.</summary>
  public const string NoTagsText = "No tags yet; a Records manager adds them in Settings → Tags.";

  /// <summary>"Routed to me"'s tooltip while no Access tag is routed to the user's groups (POC-5b).</summary>
  public const string NoRoutedTagsText = "No Access tag is routed to your groups";

  /// <summary>"Routed to me"'s tooltip while it can be used.</summary>
  public const string RoutedToMeTip = "Only documents carrying an Access tag your groups may remove";

  /// <summary>The panel's text when there are no document types yet.</summary>
  public const string NoDocumentTypesText = "No document types yet; a Records manager adds them in Settings → Document types.";

  // True while a preset is being set, so clearing the hand-entered dates doesn't clear the preset.
  private bool _settingPreset;

  // Every option, archived ones included; DocumentTypeOptions and TagOptions show the visible ones.
  private List<MetadataFilterOption> _allTypeOptions = [];
  private List<MetadataFilterOption> _allTagOptions = [];

  // True while the options are rebuilt, so carrying a selection over doesn't schedule a search.
  private bool _rebuildingOptions;

  public SearchFiltersViewModel()
  {
    FileTypes = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    foreach (SearchFileTypeOption option in FileTypes)
    {
      option.PropertyChanged += OnFileTypeChanged;
    }

    SetLists([], []);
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
  /// The document type check boxes shown: "No type", then the active types, plus archived ones that are selected
  /// or, with <see cref="ShowArchived"/>, all of them.
  /// </summary>
  public ObservableCollection<MetadataFilterOption> DocumentTypeOptions { get; } = [];

  /// <summary>The tag toggle chips shown ("Any of these tags"), by the same rule as <see cref="DocumentTypeOptions"/>.</summary>
  public ObservableCollection<MetadataFilterOption> TagOptions { get; } = [];

  /// <summary>The selected document type options, "No type" included, in the panel's order.</summary>
  public IReadOnlyList<MetadataFilterOption> SelectedDocumentTypes => _allTypeOptions.Where(o => o.IsSelected).ToList();

  /// <summary>The selected tag options, in the panel's order.</summary>
  public IReadOnlyList<MetadataFilterOption> SelectedTags => _allTagOptions.Where(o => o.IsSelected).ToList();

  /// <summary><c>true</c> when at least one tag exists (archived ones count).</summary>
  public bool HasTags => _allTagOptions.Count > 0;

  /// <summary><c>true</c> when at least one document type exists (archived ones count).</summary>
  public bool HasDocumentTypes => _allTypeOptions.Count > 1;

  /// <summary>
  /// "Routed to me" (POC-5b, decision 6): only documents carrying an Access tag the user's groups may remove.
  /// Applies at once.
  /// </summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActiveCount), nameof(Label), nameof(HasActiveFilters))]
  public partial bool RoutedToMe { get; set; }

  /// <summary>Whether an Access tag is routed to the user's groups; without one, "Routed to me" is disabled.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(RoutedToMeTooltip), nameof(IsRoutedToMeEnabled))]
  public partial bool HasRoutedTags { get; private set; }

  /// <summary>Whether "Routed to me" can be switched: an Access tag is routed to the user, or it is on (so it can be switched off).</summary>
  public bool IsRoutedToMeEnabled => HasRoutedTags || RoutedToMe;

  /// <summary>"Routed to me"'s tooltip: what it does, or why it is disabled.</summary>
  public string RoutedToMeTooltip => HasRoutedTags ? RoutedToMeTip : NoRoutedTagsText;

  /// <summary>Says whether an Access tag is routed to the user (from <c>GET /api/access-tags</c>).</summary>
  public void SetRouting(bool hasRoutedTags) => HasRoutedTags = hasRoutedTags;

  /// <summary><c>true</c> when archived document types and tags are listed too.</summary>
  [ObservableProperty]
  public partial bool ShowArchived { get; set; }

  /// <summary>
  /// How many filters are set. The file types count as one filter, and so does each date range.
  /// </summary>
  public int ActiveCount =>
    Count(!string.IsNullOrWhiteSpace(FileName))
    + Count(!string.IsNullOrWhiteSpace(Author))
    + Count(!string.IsNullOrWhiteSpace(DocumentNumbers))
    + Count(FileTypes.Any(t => t.IsSelected))
    + Count(UploadedPreset != UploadedPreset.None || UploadedFrom is not null || UploadedTo is not null)
    + Count(CreatedFrom is not null || CreatedTo is not null)
    + Count(_allTypeOptions.Any(o => o.IsSelected))
    + Count(_allTagOptions.Any(o => o.IsSelected))
    + Count(RoutedToMe);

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
      case SearchFilterKind.DocumentType:
        Unselect(_allTypeOptions);
        break;
      case SearchFilterKind.Tag:
        Unselect(_allTagOptions);
        break;
      case SearchFilterKind.RoutedToMe:
        RoutedToMe = false;
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown filter.");
    }
  }

  /// <summary>
  /// Replaces the document type and tag options with the lists' entries, keeping what was selected (a selected
  /// entry the lists no longer hold stays, under its old name).
  /// </summary>
  /// <param name="documentTypes">Every document type, archived ones included.</param>
  /// <param name="tags">Every tag, archived ones included.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <param name="accessTip">Returns an Access tag's shield tooltip with its grants (POC-5b); <c>null</c> for "Access tag".</param>
  public void SetLists(IReadOnlyList<DocumentTypeSummary> documentTypes, IReadOnlyList<TagSummary> tags, Func<Guid, string>? accessTip = null)
  {
    ArgumentNullException.ThrowIfNull(documentTypes);
    ArgumentNullException.ThrowIfNull(tags);

    List<MetadataFilterOption> typeOptions = [new MetadataFilterOption(null, NoTypeName, isArchived: false)];
    typeOptions.AddRange(documentTypes.Select(t => new MetadataFilterOption(t.Id, t.Name, t.Archived)));
    List<MetadataFilterOption> tagOptions = tags
      .Select(t => new MetadataFilterOption(t.Id, t.Name, t.Archived, TagPalette.Find(t.Color), t.IsAccess, t.IsAccess ? accessTip?.Invoke(t.Id) : null))
      .ToList();

    _allTypeOptions = CarrySelection(_allTypeOptions, typeOptions);
    _allTagOptions = CarrySelection(_allTagOptions, tagOptions);
    RefreshVisibleOptions();
    OnPropertyChanged(nameof(HasTags));
    OnPropertyChanged(nameof(HasDocumentTypes));
    OnPropertyChanged(nameof(SelectedDocumentTypes));
    OnPropertyChanged(nameof(SelectedTags));
  }

  /// <summary>
  /// Adds a tag to the tag filter (a tag chip was clicked), creating its option when the lists don't hold it.
  /// Raises <see cref="AppliesAtOnceChanged"/> when the tag wasn't selected yet.
  /// </summary>
  /// <param name="tagId">The tag's id.</param>
  /// <param name="name">The tag's name, used when the lists don't know it.</param>
  /// <param name="color">The tag's colour name, used when the lists don't know it.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void AddTagFilter(Guid tagId, string name, string? color)
  {
    ArgumentNullException.ThrowIfNull(name);
    MetadataFilterOption? option = _allTagOptions.FirstOrDefault(o => o.Id == tagId);
    if (option is null)
    {
      option = new MetadataFilterOption(tagId, name, isArchived: false, TagPalette.Find(color));
      option.PropertyChanged += OnMetadataOptionChanged;
      _allTagOptions.Add(option);
      RefreshVisibleOptions();
    }

    option.IsSelected = true;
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
      DocumentTypeIds = _allTypeOptions.Where(o => o.IsSelected).Select(o => o.Id).OfType<Guid>().ToList(),
      IncludeUntyped = _allTypeOptions.Any(o => o.IsSelected && o.Id is null),
      TagIds = _allTagOptions.Where(o => o.IsSelected).Select(o => o.Id).OfType<Guid>().ToList(),
      RoutedToMe = RoutedToMe,
    };
    return true;
  }

  private static void Unselect(IEnumerable<MetadataFilterOption> options)
  {
    foreach (MetadataFilterOption option in options)
    {
      option.IsSelected = false;
    }
  }

  // Keeps the old selection on the new options; a selected option the new list lacks is kept as it was.
  private List<MetadataFilterOption> CarrySelection(List<MetadataFilterOption> previous, List<MetadataFilterOption> next)
  {
    foreach (MetadataFilterOption old in previous)
    {
      old.PropertyChanged -= OnMetadataOptionChanged;
    }

    _rebuildingOptions = true;
    try
    {
      foreach (MetadataFilterOption old in previous.Where(o => o.IsSelected))
      {
        MetadataFilterOption? match = next.FirstOrDefault(o => o.Id == old.Id);
        if (match is null)
        {
          next.Add(old);
        }
        else
        {
          match.IsSelected = true;
        }
      }
    }
    finally
    {
      _rebuildingOptions = false;
    }

    foreach (MetadataFilterOption option in next)
    {
      option.PropertyChanged += OnMetadataOptionChanged;
    }

    return next;
  }

  private void RefreshVisibleOptions()
  {
    Replace(DocumentTypeOptions, _allTypeOptions.Where(IsShown));
    Replace(TagOptions, _allTagOptions.Where(IsShown));
  }

  private bool IsShown(MetadataFilterOption option) => !option.IsArchived || option.IsSelected || ShowArchived;

  private static void Replace(ObservableCollection<MetadataFilterOption> target, IEnumerable<MetadataFilterOption> items)
  {
    List<MetadataFilterOption> wanted = items.ToList();
    if (wanted.SequenceEqual(target))
    {
      return;
    }

    target.Clear();
    foreach (MetadataFilterOption item in wanted)
    {
      target.Add(item);
    }
  }

  partial void OnShowArchivedChanged(bool value) => RefreshVisibleOptions();

  partial void OnRoutedToMeChanged(bool value)
  {
    OnPropertyChanged(nameof(IsRoutedToMeEnabled));
    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  private void OnMetadataOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(MetadataFilterOption.IsSelected))
    {
      return;
    }

    OnPropertyChanged(nameof(ActiveCount));
    OnPropertyChanged(nameof(Label));
    OnPropertyChanged(nameof(HasActiveFilters));
    OnPropertyChanged(nameof(SelectedDocumentTypes));
    OnPropertyChanged(nameof(SelectedTags));
    if (!_rebuildingOptions)
    {
      // An archived option unselected while archived ones are hidden leaves the panel.
      RefreshVisibleOptions();
      AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
    }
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