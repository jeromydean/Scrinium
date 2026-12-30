using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search's filters, shown by the filter overlay and the quick filter row (UI-46): file name, document numbers, file
/// types in groups, the authors, the upload preset or range, the creation range, POC-5's document types and tags (<see cref="SetLists"/>) and POC-6's Uploaded by. POC-6 adds
/// each option's count and the uploads histogram from the facets answer (<see cref="ApplyFacets"/>, merged by
/// <see cref="FacetOptions"/>). The filters are sent when the search runs, through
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

  /// <summary>What leaving out "No type" means.</summary>
  public const string HasTypeText = "has a type";

  /// <summary>The name of the option for documents without tags of any kind (SEARCH-23).</summary>
  public const string NoTagsName = "No tags";

  /// <summary>What leaving out "No tags" means.</summary>
  public const string HasTagText = "has a tag";

  /// <summary>The panel's text when there are no tags yet.</summary>
  public const string NoTagsText = "No tags yet; a Records manager adds them in Settings → Tags.";

  /// <summary>The Author list's text when no document that matches has an author (UI-46).</summary>
  public const string NoAuthorsText = "No authors in these documents.";

  /// <summary>Shown in place of the tag chips when no document found has a tag.</summary>
  public const string NoFoundTagsText = "No tags on these documents.";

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

  // True while picking a tag or "No tags" turns off the other, which is part of the same change.
  private bool _unpickingTags;

  // The last facets answer (POC-6), or null before the first one or after a failure.
  private SearchFacets? _facets;

  // Every Uploaded by option made so far, by principal id: the caller, the selected people (kept with their names when
  // they drop out of the top uploaders) and earlier uploaders.
  private readonly Dictionary<string, UploaderFilterOption> _uploaders = new(StringComparer.Ordinal);

  // Every author option made so far, by exact name, as _uploaders.
  private readonly Dictionary<string, AuthorFilterOption> _authors = new(StringComparer.Ordinal);

  // True after a Find box asked for a longer list, until the counts answer.
  private bool _isFindLoading;

  // True while the Find boxes are emptied together.
  private bool _clearingFinds;

  public SearchFiltersViewModel()
  {
    FileTypes = SearchFileTypes.All.Select(t => new SearchFileTypeOption(t)).ToList();
    FileTypeGroups = SearchFileTypes.Groups
      .Select(g => new FileTypeGroupOption(g, g.Types.Select(t => FileTypes.Single(o => o.FileType == t)).ToList()))
      .ToList();
    DocumentTypeFind = new FilterFind("Find a document type", OnFindChanged);
    TagFind = new FilterFind("Find a tag", OnFindChanged);
    UploaderFind = new FilterFind("Find a person", OnFindChanged);
    AuthorFind = new FilterFind("Find an author", OnFindChanged);
    Panel.PropertyChanged += (_, _) =>
    {
      if (!Panel.IsOpen)
      {
        ClearFinds();
      }
    };
    foreach (SearchFileTypeOption option in FileTypes)
    {
      option.PropertyChanged += OnFileTypeChanged;
    }

    NoTags.PropertyChanged += OnMetadataOptionChanged;
    Status.Changed += OnWorkFilterChanged;
    AssignedTo.Changed += OnWorkFilterChanged;
    AssignedTo.LimitChanged += (_, _) => FacetLimitsChanged?.Invoke(this, EventArgs.Empty);
    DayFilters = [DocumentDate, Due, Expires];
    foreach (DayFilterViewModel day in DayFilters)
    {
      day.Changed += OnWorkFilterChanged;
    }

    SetLists([], []);
  }

  /// <summary>
  /// Raised when a filter that applies at once changed: a file type, the upload preset or a date.
  /// </summary>
  public event EventHandler? AppliesAtOnceChanged;

  /// <summary>Raised when "Show all" (tags) or "Show more" (uploaders, authors) was switched: the counts must be asked again with the new limits.</summary>
  public event EventHandler? FacetLimitsChanged;

  /// <summary>Whether the filter overlay is open (UI-38); it never docks (UI-44). Closing it keeps the filters.</summary>
  public SidePanelState Panel { get; } = new() { CanDock = false };

  /// <summary>
  /// <c>true</c> when the file name or document number text changed since the filters were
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

  /// <summary>The file types in their groups (UI-46), each with a check box over its types.</summary>
  public IReadOnlyList<FileTypeGroupOption> FileTypeGroups { get; }

  /// <summary>The Find box over the document types (UI-46).</summary>
  public FilterFind DocumentTypeFind { get; }

  /// <summary>The Find box over the tags.</summary>
  public FilterFind TagFind { get; }

  /// <summary>The Find box over the uploaders.</summary>
  public FilterFind UploaderFind { get; }

  /// <summary>The Find box over the authors.</summary>
  public FilterFind AuthorFind { get; }

  /// <summary>The Status filter (WORK-1).</summary>
  public StatusFilterViewModel Status { get; } = new();

  /// <summary>The Assigned to filter (WORK-1).</summary>
  public AssigneeFilterViewModel AssignedTo { get; } = new();

  /// <summary>The document date's filter (WORK-1).</summary>
  public DayFilterViewModel DocumentDate { get; } = DayFilterViewModel.ForDocumentDate();

  /// <summary>The due date's filter (WORK-1).</summary>
  public DayFilterViewModel Due { get; } = DayFilterViewModel.ForDue();

  /// <summary>The expiry date's filter (WORK-1).</summary>
  public DayFilterViewModel Expires { get; } = DayFilterViewModel.ForExpires();

  /// <summary>The three filters by a document's own days, in the order shown.</summary>
  public IReadOnlyList<DayFilterViewModel> DayFilters { get; }

  /// <summary>Which of the optional filters a document the user can see uses (WORK-1); one nothing uses is hidden.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsStatusVisible), nameof(IsAssignedToVisible), nameof(IsDocumentDateVisible), nameof(IsDueVisible), nameof(IsExpiresVisible), nameof(ShowArchivedText))]
  public partial UsedFilters Used { get; set; } = UsedFilters.None;

  /// <summary>Whether the Status filter shows: a document has a status, or the filter is set.</summary>
  public bool IsStatusVisible => IsVisible(SearchFilterKind.Status);

  /// <summary>Whether the Assigned to filter shows.</summary>
  public bool IsAssignedToVisible => IsVisible(SearchFilterKind.AssignedTo);

  /// <summary>Whether the document date's filter shows.</summary>
  public bool IsDocumentDateVisible => IsVisible(SearchFilterKind.DocumentDate);

  /// <summary>Whether the due date's filter shows.</summary>
  public bool IsDueVisible => IsVisible(SearchFilterKind.Due);

  /// <summary>Whether the expiry date's filter shows.</summary>
  public bool IsExpiresVisible => IsVisible(SearchFilterKind.Expires);

  /// <summary>The text of the "Show archived" check box; statuses are named once they are used.</summary>
  public string ShowArchivedText => IsStatusVisible ? "Show archived types, statuses and tags" : "Show archived types and tags";

  /// <summary>
  /// Whether a filter shows (WORK-1): the optional ones only while a document uses them or they are set, every other one always.
  /// </summary>
  public bool IsVisible(SearchFilterKind kind) => kind switch
  {
    SearchFilterKind.Status => Used.Status || Status.IsSet,
    SearchFilterKind.AssignedTo => Used.AssignedTo || AssignedTo.IsSet,
    SearchFilterKind.DocumentDate => Used.DocumentDate || DocumentDate.IsSet,
    SearchFilterKind.Due => Used.Due || Due.IsSet,
    SearchFilterKind.Expires => Used.Expires || Expires.IsSet,
    _ => true,
  };

  /// <summary>Shows a filter from now on: a document just got its first value (WORK-1). Filters that always show are ignored.</summary>
  public void MarkUsed(SearchFilterKind kind) => Used = kind switch
  {
    SearchFilterKind.Status => Used with { Status = true },
    SearchFilterKind.AssignedTo => Used with { AssignedTo = true },
    SearchFilterKind.DocumentDate => Used with { DocumentDate = true },
    SearchFilterKind.Due => Used with { Due = true },
    SearchFilterKind.Expires => Used with { Expires = true },
    _ => Used,
  };

  /// <summary>
  /// The document type check boxes shown: the active types, plus archived ones that are selected or, with
  /// <see cref="ShowArchived"/>, all of them, then "No type" last. With counts and without <see cref="ShowAllDocumentTypes"/>,
  /// only the selected types and the <see cref="FacetOptions.ShortCount"/> with the most documents (UI-41).
  /// </summary>
  public ObservableCollection<MetadataFilterOption> DocumentTypeOptions { get; } = [];

  /// <summary>The tag toggle chips shown, by the same rule as <see cref="DocumentTypeOptions"/>.</summary>
  public ObservableCollection<MetadataFilterOption> TagOptions { get; } = [];

  /// <summary>The "No tags" check box under the tags (SEARCH-23). It can't be picked together with a tag.</summary>
  public MetadataFilterOption NoTags { get; } = new(null, NoTagsName, isArchived: false);

  /// <summary>Whether "No tags" is shown: there are tags, and Find's text matches it.</summary>
  [ObservableProperty]
  public partial bool IsNoTagsVisible { get; private set; }

  /// <summary><c>true</c> when a document needs every picked tag, <c>false</c> when one is enough (SEARCH-23). Not remembered.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsAnyTag))]
  public partial bool MatchAllTags { get; set; } = true;

  /// <summary>The "Any" side of the switch.</summary>
  public bool IsAnyTag
  {
    get => !MatchAllTags;
    set => MatchAllTags = !value;
  }

  /// <summary>The Uploaded by check boxes shown (POC-6, UI-11): "Me" first, then the selected people and the top uploaders.</summary>
  public ObservableCollection<UploaderFilterOption> UploaderOptions { get; } = [];

  /// <summary>The Author check boxes shown (UI-46): the selected names and the most frequent ones.</summary>
  public ObservableCollection<AuthorFilterOption> AuthorOptions { get; } = [];

  /// <summary>The selected authors, by name.</summary>
  public IReadOnlyList<AuthorFilterOption> SelectedAuthors => AuthorsBy(FilterOptionState.Picked);

  /// <summary>The picked and left-out authors in words (<see cref="FilterWords"/>).</summary>
  public IReadOnlyList<string> AuthorWords => FilterWords.Of(_authors.Values.OrderBy(o => o.Name, StringComparer.CurrentCulture), o => o.Name);

  /// <summary>Whether there are tags, but none on the documents found (UI-46): the list then says so instead of being blank.</summary>
  [ObservableProperty]
  public partial bool HasNoFoundTags { get; private set; }

  /// <summary>Whether the Author list has nothing to show.</summary>
  [ObservableProperty]
  public partial bool HasNoAuthors { get; private set; } = true;

  /// <summary>The selected uploaders, "Me" first.</summary>
  public IReadOnlyList<UploaderFilterOption> SelectedUploaders => UploadersBy(FilterOptionState.Picked);

  /// <summary>The picked and left-out uploaders in words (<see cref="FilterWords"/>).</summary>
  public IReadOnlyList<string> UploaderWords =>
    FilterWords.Of(SelectedUploaders.Select(o => o.Label), UploadersBy(FilterOptionState.LeftOut).Select(o => o.Label));

  /// <summary>"Show all" under Tags: up to <see cref="FacetOptions.ShowAllLimit"/> tags instead of the top 10.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(TagsMoreText), nameof(IsTagsMoreVisible), nameof(TagLimit))]
  public partial bool ShowAllTags { get; set; }

  /// <summary>"Show more" under Uploaded by: up to <see cref="FacetOptions.ShowAllLimit"/> uploaders instead of the top 10.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(UploadersMoreText), nameof(IsUploadersMoreVisible), nameof(UploaderLimit))]
  public partial bool ShowAllUploaders { get; set; }

  /// <summary>"Show all" under Document type: every type instead of the top ones (UI-41). The counts are already here, so nothing is asked again.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(DocumentTypesMoreText))]
  public partial bool ShowAllDocumentTypes { get; set; }

  /// <summary>"Show more" under Author: up to <see cref="FacetOptions.ShowAllLimit"/> names instead of the top 10.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(AuthorsMoreText), nameof(IsAuthorsMoreVisible), nameof(AuthorLimit))]
  public partial bool ShowAllAuthors { get; set; }

  /// <summary>Whether the Document type link shows: the short list leaves some out, also while all are shown.</summary>
  [ObservableProperty]
  public partial bool HasMoreDocumentTypes { get; private set; }

  /// <summary>The Document type link: "Show all", or "Show less" while all are shown.</summary>
  public string DocumentTypesMoreText => ShowAllDocumentTypes ? "Show less" : "Show all";

  /// <summary>How many tags the facets request asks for.</summary>
  public int TagLimit => FacetOptions.Limit(ShowAllTags);

  /// <summary>How many uploaders the facets request asks for.</summary>
  public int UploaderLimit => FacetOptions.Limit(ShowAllUploaders);

  /// <summary>How many authors the facets request asks for.</summary>
  public int AuthorLimit => FacetOptions.Limit(ShowAllAuthors);

  /// <summary><c>true</c> when there may be more authors than the panel shows.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsAuthorsMoreVisible))]
  public partial bool HasMoreAuthors { get; private set; }

  /// <summary>The Author link: "Show more", or "Show less" while more are shown.</summary>
  public string AuthorsMoreText => ShowAllAuthors ? "Show less" : "Show more";

  /// <summary>Whether the Author link shows: there are more, or more are shown (to go back).</summary>
  public bool IsAuthorsMoreVisible => ShowAllAuthors || HasMoreAuthors;

  /// <summary><c>true</c> when the facets answer has more tags than the panel shows.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsTagsMoreVisible))]
  public partial bool HasMoreTags { get; private set; }

  /// <summary><c>true</c> when the facets answer has more uploaders than the panel shows.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsUploadersMoreVisible))]
  public partial bool HasMoreUploaders { get; private set; }

  /// <summary>The Tags link: "Show all", or "Show less" while all are shown.</summary>
  public string TagsMoreText => ShowAllTags ? "Show less" : "Show all";

  /// <summary>The Uploaded by link: "Show more", or "Show less" while more are shown.</summary>
  public string UploadersMoreText => ShowAllUploaders ? "Show less" : "Show more";

  /// <summary>Whether the Tags link shows: there are more, or all are shown (to go back).</summary>
  public bool IsTagsMoreVisible => ShowAllTags || HasMoreTags;

  /// <summary>Whether the Uploaded by link shows: there are more, or more are shown (to go back).</summary>
  public bool IsUploadersMoreVisible => ShowAllUploaders || HasMoreUploaders;

  /// <summary>The "Routed to me" count from the facets answer, or <c>null</c> while unknown.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(RoutedToMeLabel))]
  public partial long? RoutedToMeCount { get; private set; }

  /// <summary>The toggle's text: "Routed to me", or "Routed to me (7)" with a count.</summary>
  public string RoutedToMeLabel => RoutedToMeCount is long count ? "Routed to me (" + FacetCountText.Of(count) + ")" : "Routed to me";

  /// <summary>The uploads histogram's bars from the facets answer; empty while there is none.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasUploadBars), nameof(UploadHistogramSummary))]
  public partial IReadOnlyList<UploadHistogramBar> UploadBars { get; private set; } = [];

  /// <summary><c>true</c> while the histogram has bars to show.</summary>
  public bool HasUploadBars => UploadBars.Count > 0;

  /// <summary>The histogram's accessible name (<see cref="UploadHistogramBar.Describe"/>).</summary>
  public string UploadHistogramSummary => UploadHistogramBar.Describe(UploadBars);

  /// <summary>The selected document type options, "No type" included, in the panel's order.</summary>
  public IReadOnlyList<MetadataFilterOption> SelectedDocumentTypes => _allTypeOptions.Where(o => o.IsSelected).ToList();

  /// <summary>The selected tag options, in the panel's order.</summary>
  public IReadOnlyList<MetadataFilterOption> SelectedTags => _allTagOptions.Where(o => o.IsSelected).ToList();

  /// <summary>The picked and left-out document types in words (<see cref="FilterWords"/>).</summary>
  public IReadOnlyList<string> DocumentTypeWords => FilterWords.Of(
    SelectedDocumentTypes.Select(o => o.Name),
    _allTypeOptions.Where(o => o.IsExcluded && o.Id is not null).Select(o => o.Name),
    _allTypeOptions.Any(o => o.IsExcluded && o.Id is null) ? HasTypeText : null);

  /// <summary>The picked and left-out tags in words (<see cref="FilterWords"/>), "No tags" among them.</summary>
  public IReadOnlyList<string> TagWords => FilterWords.Of(
    [.. SelectedTags.Select(o => o.Name), .. NoTags.IsSelected ? new[] { NoTagsName } : []],
    _allTagOptions.Where(o => o.IsExcluded).Select(o => o.Name),
    NoTags.IsExcluded ? HasTagText : null);

  /// <summary>The picked and left-out file types in words; a group goes by its own name when that holds for all its types.</summary>
  public IReadOnlyList<string> FileTypeWords => FilterWords.Of(FileTypeNames(FilterOptionState.Picked), FileTypeNames(FilterOptionState.LeftOut));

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
    + Count(_authors.Values.Any(o => o.IsSet))
    + Count(!string.IsNullOrWhiteSpace(DocumentNumbers))
    + Count(FileTypes.Any(t => t.IsSet))
    + Count(UploadedPreset != UploadedPreset.None || UploadedFrom is not null || UploadedTo is not null)
    + Count(CreatedFrom is not null || CreatedTo is not null)
    + Count(_allTypeOptions.Any(o => o.IsSet))
    + Count(NoTags.IsSet || _allTagOptions.Any(o => o.IsSet))
    + Count(RoutedToMe)
    + Count(_uploaders.Values.Any(o => o.IsSet))
    + Count(Status.IsSet)
    + Count(AssignedTo.IsSet)
    + DayFilters.Count(d => d.IsSet);

  /// <summary><c>true</c> when at least one filter is set.</summary>
  public bool HasActiveFilters => ActiveCount > 0;

  /// <summary>The filter button's text: "Filters", or "Filters (2)" when two are set.</summary>
  public string Label =>
    ActiveCount == 0 ? "Filters" : string.Format(CultureInfo.InvariantCulture, "Filters ({0})", ActiveCount);

  /// <summary>Empties every filter, and sets the tags back to All.</summary>
  public void Clear()
  {
    foreach (SearchFilterKind kind in Enum.GetValues<SearchFilterKind>())
    {
      Remove(kind);
    }

    MatchAllTags = true;
  }

  /// <summary>Empties one filter.</summary>
  /// <param name="kind">The filter to empty.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> isn't a known filter.</exception>
  public void Remove(SearchFilterKind kind)
  {
    switch (kind)
    {
      case SearchFilterKind.FileType:
        TurnOff(FileTypes);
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
        TurnOff(_authors.Values);
        break;
      case SearchFilterKind.FileName:
        FileName = null;
        break;
      case SearchFilterKind.DocumentType:
        TurnOff(_allTypeOptions);
        break;
      case SearchFilterKind.Tag:
        TurnOff([.. _allTagOptions, NoTags]);
        break;
      case SearchFilterKind.RoutedToMe:
        RoutedToMe = false;
        break;
      case SearchFilterKind.UploadedBy:
        TurnOff(_uploaders.Values);
        break;
      case SearchFilterKind.Status:
        Status.Clear();
        break;
      case SearchFilterKind.AssignedTo:
        AssignedTo.Clear();
        break;
      case SearchFilterKind.DocumentDate:
        DocumentDate.Clear();
        break;
      case SearchFilterKind.Due:
        Due.Clear();
        break;
      case SearchFilterKind.Expires:
        Expires.Clear();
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
  /// <param name="statuses">Every document status (WORK-1), archived ones included; <c>null</c> for none.</param>
  public void SetLists(
    IReadOnlyList<DocumentTypeSummary> documentTypes,
    IReadOnlyList<TagSummary> tags,
    Func<Guid, string>? accessTip = null,
    IReadOnlyList<StatusSummary>? statuses = null)
  {
    ArgumentNullException.ThrowIfNull(documentTypes);
    ArgumentNullException.ThrowIfNull(tags);

    List<MetadataFilterOption> typeOptions = documentTypes.Select(t => new MetadataFilterOption(t.Id, t.Name, t.Archived)).ToList();
    typeOptions.Add(new MetadataFilterOption(null, NoTypeName, isArchived: false));
    List<MetadataFilterOption> tagOptions = tags
      .Select(t => new MetadataFilterOption(t.Id, t.Name, t.Archived, TagPalette.Find(t.Color), t.IsAccess, t.IsAccess ? accessTip?.Invoke(t.Id) : null))
      .ToList();

    Status.SetStatuses(statuses ?? []);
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
  /// <param name="state">What the option does from now on.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void AddTagFilter(Guid tagId, string name, string? color, FilterOptionState state = FilterOptionState.Picked)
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

    option.State = state;
  }

  /// <summary>
  /// Selects a document type (a segment of Home's chart, UI-23a), creating its option when the lists don't hold it.
  /// Raises <see cref="AppliesAtOnceChanged"/> when it wasn't selected yet.
  /// </summary>
  /// <param name="typeId">The type's id.</param>
  /// <param name="name">The type's name, used when the lists don't know it.</param>
  /// <param name="state">What the option does from now on.</param>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void AddDocumentTypeFilter(Guid typeId, string name, FilterOptionState state = FilterOptionState.Picked)
  {
    ArgumentNullException.ThrowIfNull(name);
    MetadataFilterOption? option = _allTypeOptions.FirstOrDefault(o => o.Id == typeId);
    if (option is null)
    {
      option = new MetadataFilterOption(typeId, name, isArchived: false);
      option.PropertyChanged += OnMetadataOptionChanged;

      // Before "No type", which stays last.
      _allTypeOptions.Insert(Math.Max(0, _allTypeOptions.Count - 1), option);
      RefreshVisibleOptions();
    }

    option.State = state;
  }

  /// <summary>Adds an author to the filter (a name was clicked, UI-46), creating the option when no answer named it.</summary>
  /// <param name="name">The exact name.</param>
  /// <param name="state">What the option does from now on.</param>
  /// <exception cref="ArgumentException"><paramref name="name"/> is blank.</exception>
  public void AddAuthorFilter(string name, FilterOptionState state = FilterOptionState.Picked)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    if (!_authors.TryGetValue(name, out AuthorFilterOption? option))
    {
      option = CreateAuthor(name);
    }

    option.State = state;
    RefreshVisibleOptions();
  }

  /// <summary>Adds an uploader to the filter (a name was clicked in Details, UI-46), creating the option when no answer named them.</summary>
  /// <param name="principalId">The uploader's principal id.</param>
  /// <param name="name">Their name, used when the options don't know them.</param>
  /// <param name="isMe"><c>true</c> for the caller.</param>
  /// <param name="state">What the option does from now on.</param>
  /// <exception cref="ArgumentException"><paramref name="principalId"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public void AddUploaderFilter(string principalId, string name, bool isMe, FilterOptionState state = FilterOptionState.Picked)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(principalId);
    ArgumentNullException.ThrowIfNull(name);
    if (!_uploaders.TryGetValue(principalId, out UploaderFilterOption? option))
    {
      option = new UploaderFilterOption(principalId, name, isMe);
      AddUploader(option);
    }

    option.State = state;
    RefreshVisibleOptions();
  }

  /// <summary>Does what a link says (UI-46, SEARCH-23): adds its value to the filter, makes it the only one, or leaves it out.</summary>
  /// <param name="link">The value.</param>
  /// <exception cref="ArgumentNullException"><paramref name="link"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="link"/> is for a filter that has no links.</exception>
  public void AddFilter(FilterLink link)
  {
    ArgumentNullException.ThrowIfNull(link);
    if (link.Action == FilterLinkAction.Only)
    {
      Remove(link.Kind);
    }

    FilterOptionState state = link.Action == FilterLinkAction.LeaveOut ? FilterOptionState.LeftOut : FilterOptionState.Picked;
    switch (link.Kind)
    {
      case SearchFilterKind.Tag:
        AddTagFilter(Guid.Parse(link.Value), link.Text, link.TagColor, state);
        break;
      case SearchFilterKind.DocumentType:
        AddDocumentTypeFilter(Guid.Parse(link.Value), link.Text, state);
        break;
      case SearchFilterKind.Author:
        AddAuthorFilter(link.Value, state);
        break;
      case SearchFilterKind.UploadedBy:
        AddUploaderFilter(link.Value, link.Text, link.IsMe, state);
        break;
      case SearchFilterKind.Status:
        Status.Add(Guid.Parse(link.Value), link.Text, link.StatusCategory, state);
        break;
      case SearchFilterKind.AssignedTo:
        AssignedTo.Add(link.Value, link.Text, link.IsMe, state);
        break;
      default:
        throw new ArgumentException("No link filters by this.", nameof(link));
    }
  }

  /// <summary>Empties the Find boxes (a list was closed), so a list never opens narrowed by an old text.</summary>
  public void ClearFinds()
  {
    _clearingFinds = true;
    try
    {
      DocumentTypeFind.Text = null;
      TagFind.Text = null;
      UploaderFind.Text = null;
      AuthorFind.Text = null;
      Status.Find.Text = null;
      AssignedTo.Find.Text = null;
    }
    finally
    {
      _clearingFinds = false;
    }

    RefreshVisibleOptions();
  }

  /// <summary>
  /// Shows a facets answer's counts beside the options, the "Routed to me" count and the uploads histogram (POC-6); with
  /// <c>null</c> (no answer, or it failed) the counts and the histogram are hidden and every option is listed as before.
  /// </summary>
  /// <param name="facets">The answer, or <c>null</c>.</param>
  public void ApplyFacets(SearchFacets? facets)
  {
    _facets = facets;
    _isFindLoading = false;
    RoutedToMeCount = facets?.RoutedToMe;
    UploadBars = facets is null ? [] : UploadHistogramBar.From(facets.Uploaded);
    IEnumerable<SelectableFilterOption> options = [.. FileTypes, .. _allTypeOptions, .. _allTagOptions, NoTags, .. _uploaders.Values, .. _authors.Values];
    foreach (SelectableFilterOption option in options)
    {
      option.StopAwaitingCount();
    }

    Status.ApplyCounts(facets);
    AssignedTo.ApplyCounts(facets);
    DocumentDate.ApplyCounts(facets?.DocumentDate);
    Due.ApplyCounts(facets?.Due);
    Expires.ApplyCounts(facets?.Expires);
    if (facets is not null)
    {
      Used = UsedBy(facets);
    }

    RefreshVisibleOptions();
  }

  /// <summary>
  /// Makes the caller's "Me" option (from <c>GET /api/me</c>), so it shows before the first counts arrive and its id is
  /// what the filter sends.
  /// </summary>
  /// <param name="principalId">The caller's principal id.</param>
  /// <param name="displayName">The caller's name.</param>
  /// <exception cref="ArgumentNullException"><paramref name="displayName"/> is null.</exception>
  public void SetCaller(Guid principalId, string displayName)
  {
    ArgumentNullException.ThrowIfNull(displayName);
    AssignedTo.SetCaller(principalId, displayName);
    string id = principalId.ToString();
    if (!_uploaders.ContainsKey(id))
    {
      AddUploader(new UploaderFilterOption(id, displayName, isMe: true));
      RefreshVisibleOptions();
    }
  }

  /// <summary>
  /// Sets the Uploaded range to whole days (an uploads histogram bar was clicked): clears the preset and opens the
  /// range pickers. Raises <see cref="AppliesAtOnceChanged"/>.
  /// </summary>
  /// <param name="from">The first day.</param>
  /// <param name="to">The last day.</param>
  /// <exception cref="ArgumentException"><paramref name="from"/> is after <paramref name="to"/>.</exception>
  public void SetUploadedRange(DateOnly from, DateOnly to)
  {
    if (from > to)
    {
      throw new ArgumentException("The first day is after the last.", nameof(from));
    }

    _settingPreset = true;
    try
    {
      UploadedPreset = UploadedPreset.None;
      UploadedFrom = from.ToDateTime(TimeOnly.MinValue);
      UploadedTo = to.ToDateTime(TimeOnly.MinValue);
      IsUploadedRangeOpen = true;
    }
    finally
    {
      _settingPreset = false;
    }

    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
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

    if (DayFilters.FirstOrDefault(d => d.IsRangeInvalid) is { } invalid)
    {
      errorMessage = invalid.RangeError;
      return false;
    }

    if (ActiveCount == 0)
    {
      return true;
    }

    filters = new SearchFilters
    {
      DocumentNumbers = numbers,
      ContentTypes = ContentTypes(FilterOptionState.Picked),
      FileName = Blank(FileName),
      AuthorNames = SelectedAuthors.Select(o => o.Name).ToList(),
      UploadedFrom = uploadedFrom,
      UploadedTo = uploadedTo,
      CreatedFrom = createdFrom,
      CreatedTo = createdTo,
      DocumentTypeIds = Ids(_allTypeOptions, FilterOptionState.Picked),
      IncludeUntyped = _allTypeOptions.Any(o => o.IsSelected && o.Id is null),
      TagIds = Ids(_allTagOptions, FilterOptionState.Picked),
      AllTags = MatchAllTags && _allTagOptions.Any(o => o.IsSelected),
      IncludeUntagged = NoTags.IsSelected,
      RoutedToMe = RoutedToMe,
      UploadedBy = SelectedUploaders.Select(o => o.PrincipalId).ToList(),
      StatusCategories = Status.SelectedCategories,
      StatusIds = Status.SelectedStatusIds,
      IncludeNoStatus = Status.NoStatus.IsSelected,
      AssignedTo = AssignedTo.Selected.Select(o => o.PrincipalId).OfType<string>().ToList(),
      IncludeUnassigned = AssignedTo.Unassigned.IsSelected,
      DocumentDate = DocumentDate.Selection,
      Due = Due.Selection,
      Expires = Expires.Selection,
      Excluded = new SearchExclusions
      {
        ContentTypes = ContentTypes(FilterOptionState.LeftOut),
        AuthorNames = AuthorsBy(FilterOptionState.LeftOut).Select(o => o.Name).ToList(),
        DocumentTypeIds = Ids(_allTypeOptions, FilterOptionState.LeftOut),
        Untyped = _allTypeOptions.Any(o => o.IsExcluded && o.Id is null),
        TagIds = Ids(_allTagOptions, FilterOptionState.LeftOut),
        Untagged = NoTags.IsExcluded,
        UploadedBy = UploadersBy(FilterOptionState.LeftOut).Select(o => o.PrincipalId).ToList(),
        StatusCategories = Status.ExcludedCategories,
        StatusIds = Status.ExcludedStatusIds,
        NoStatus = Status.NoStatus.IsExcluded,
        AssignedTo = AssignedTo.Excluded.Select(o => o.PrincipalId).OfType<string>().ToList(),
        Unassigned = AssignedTo.Unassigned.IsExcluded,
      },
    };
    return true;
  }

  private static List<Guid> Ids(IEnumerable<MetadataFilterOption> options, FilterOptionState state) =>
    options.Where(o => o.State == state).Select(o => o.Id).OfType<Guid>().ToList();

  private List<string> ContentTypes(FilterOptionState state) =>
    FileTypes.Where(t => t.State == state).Select(t => t.FileType.ContentType).ToList();

  private List<AuthorFilterOption> AuthorsBy(FilterOptionState state) =>
    _authors.Values.Where(o => o.State == state).OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList();

  private List<UploaderFilterOption> UploadersBy(FilterOptionState state) =>
    _uploaders.Values.Where(o => o.State == state).OrderBy(o => o.IsMe ? 0 : 1).ThenBy(o => o.Name, StringComparer.CurrentCulture).ToList();

  private IEnumerable<string> FileTypeNames(FilterOptionState state) =>
    FileTypeGroups.SelectMany(g => g.Types.All(t => t.State == state) ? [g.Label] : g.Types.Where(t => t.State == state).Select(t => t.Label));

  private static void TurnOff(IEnumerable<SelectableFilterOption> options)
  {
    foreach (SelectableFilterOption option in options)
    {
      option.State = FilterOptionState.Off;
    }
  }

  // Keeps what the old options did on the new ones; a picked or left-out option the new list lacks is kept as it was.
  private List<MetadataFilterOption> CarrySelection(List<MetadataFilterOption> previous, List<MetadataFilterOption> next)
  {
    foreach (MetadataFilterOption old in previous)
    {
      old.PropertyChanged -= OnMetadataOptionChanged;
    }

    _rebuildingOptions = true;
    try
    {
      foreach (MetadataFilterOption old in previous.Where(o => o.IsSet))
      {
        MetadataFilterOption? match = next.FirstOrDefault(o => o.Id == old.Id);
        if (match is null)
        {
          next.Add(old);
        }
        else
        {
          match.State = old.State;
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
    int shownTypes = _allTypeOptions.Count(o => FacetOptions.IsShown(o, ShowArchived));
    FacetRows<MetadataFilterOption> types = FacetOptions.DocumentTypes(_allTypeOptions, ShowArchived, _facets, ShowAllDocumentTypes || DocumentTypeFind.IsActive);
    FilterRows.Replace(DocumentTypeOptions, DocumentTypeFind.Apply(types.Rows, o => o.Label, shownTypes > FilterFind.MinEntries));
    HasMoreDocumentTypes = types.HasMore;
    FacetOptions.CountFileTypes(FileTypeGroups, _facets);
    FacetRows<MetadataFilterOption> tags = FacetOptions.Tags(_allTagOptions, ShowArchived, _facets, ShowAllTags);
    HasNoFoundTags = HasTags && tags.Rows.Count == 0;
    NoTags.ShowCount(_facets?.Untagged);
    IReadOnlyList<MetadataFilterOption> tagRows = HasTags ? [.. tags.Rows, NoTags] : [];
    IReadOnlyList<MetadataFilterOption> foundTags = TagFind.Apply(tagRows, o => o.Label, IsLong(tags), IsCut(ShowAllTags, _facets?.Tags.Count ?? 0), _isFindLoading);
    FilterRows.Replace(TagOptions, foundTags.Where(o => o != NoTags));
    IsNoTagsVisible = foundTags.Contains(NoTags);
    HasMoreTags = tags.HasMore;
    FacetRows<UploaderFilterOption> uploaders = FacetOptions.Uploaders(_uploaders.Values.ToList(), _facets, ShowAllUploaders, CreateUploader);
    FilterRows.Replace(UploaderOptions, UploaderFind.Apply(uploaders.Rows, o => o.Label, IsLong(uploaders), IsCut(ShowAllUploaders, _facets?.UploadedBy.Count ?? 0), _isFindLoading));
    HasMoreUploaders = uploaders.HasMore;
    FacetRows<AuthorFilterOption> authors = FacetOptions.Authors(_authors.Values.ToList(), _facets, ShowAllAuthors, CreateAuthor);
    FilterRows.Replace(AuthorOptions, AuthorFind.Apply(authors.Rows, o => o.Label, IsLong(authors), IsCut(ShowAllAuthors, _facets?.Authors?.Count ?? 0), _isFindLoading));
    HasMoreAuthors = authors.HasMore;
    HasNoAuthors = authors.Rows.Count == 0;
  }

  private static bool IsLong<T>(FacetRows<T> rows)
    where T : class => rows.HasMore || rows.Rows.Count > FilterFind.MinEntries;

  // A Find box looks through the whole list, so a list cut to the top ones asks for the rest first.
  private void OnFindChanged()
  {
    if (_clearingFinds)
    {
      return;
    }

    bool tags = TagFind.IsActive && HasMoreTags && !ShowAllTags;
    bool uploaders = UploaderFind.IsActive && HasMoreUploaders && !ShowAllUploaders;
    bool authors = AuthorFind.IsActive && HasMoreAuthors && !ShowAllAuthors;
    _isFindLoading |= tags || uploaders || authors;
    ShowAllTags |= tags;
    ShowAllUploaders |= uploaders;
    ShowAllAuthors |= authors;
    RefreshVisibleOptions();
  }

  // Whether the answer's list was full at the largest limit, so more entries exist than are listed.
  private static bool IsCut(bool showAll, int listed) => showAll && listed >= FacetOptions.ShowAllLimit;

  private AuthorFilterOption CreateAuthor(string name)
  {
    AuthorFilterOption option = new(name);
    _authors[name] = option;
    option.PropertyChanged += OnAuthorOptionChanged;
    return option;
  }

  private void OnAuthorOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(AuthorFilterOption.State))
    {
      return;
    }

    OnPropertyChanged(nameof(ActiveCount));
    OnPropertyChanged(nameof(Label));
    OnPropertyChanged(nameof(HasActiveFilters));
    OnPropertyChanged(nameof(SelectedAuthors));
    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  // An uploader the facets answer named: a check box that remembers its name while selected.
  private UploaderFilterOption CreateUploader(FacetUploader uploader)
  {
    UploaderFilterOption option = new(uploader.PrincipalId, uploader.DisplayName, uploader.IsMe);
    AddUploader(option);
    return option;
  }

  private void AddUploader(UploaderFilterOption option)
  {
    _uploaders[option.PrincipalId] = option;
    option.PropertyChanged += OnUploaderOptionChanged;
  }

  private void OnUploaderOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(UploaderFilterOption.State))
    {
      return;
    }

    OnPropertyChanged(nameof(ActiveCount));
    OnPropertyChanged(nameof(Label));
    OnPropertyChanged(nameof(HasActiveFilters));
    OnPropertyChanged(nameof(SelectedUploaders));
    if (!_rebuildingOptions)
    {
      AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  /// <summary>"Show all" / "Show less" under Document type.</summary>
  [RelayCommand]
  private void ToggleShowAllDocumentTypes() => ShowAllDocumentTypes = !ShowAllDocumentTypes;

  /// <summary>"Show more" / "Show less" under Author.</summary>
  [RelayCommand]
  private void ToggleShowAllAuthors() => ShowAllAuthors = !ShowAllAuthors;

  partial void OnShowAllDocumentTypesChanged(bool value) => RefreshVisibleOptions();

  partial void OnShowAllAuthorsChanged(bool value)
  {
    RefreshVisibleOptions();
    FacetLimitsChanged?.Invoke(this, EventArgs.Empty);
  }

  /// <summary>"Show all" / "Show less" under Tags.</summary>
  [RelayCommand]
  private void ToggleShowAllTags() => ShowAllTags = !ShowAllTags;

  /// <summary>"Show more" / "Show less" under Uploaded by.</summary>
  [RelayCommand]
  private void ToggleShowAllUploaders() => ShowAllUploaders = !ShowAllUploaders;

  partial void OnShowAllTagsChanged(bool value)
  {
    RefreshVisibleOptions();
    FacetLimitsChanged?.Invoke(this, EventArgs.Empty);
  }

  partial void OnShowAllUploadersChanged(bool value)
  {
    RefreshVisibleOptions();
    FacetLimitsChanged?.Invoke(this, EventArgs.Empty);
  }

  partial void OnShowArchivedChanged(bool value)
  {
    Status.ShowArchived(value);
    RefreshVisibleOptions();
  }

  // The counts say that a filter is used, too: another person may have set the first value since the last question.
  private UsedFilters UsedBy(SearchFacets facets) => new(
    Used.Status || facets.StatusCategories?.Any(c => c.Count > 0) == true,
    Used.AssignedTo || facets.AssignedTo?.Any(a => a is { PrincipalId: not null, Count: > 0 }) == true,
    Used.DocumentDate || HasDays(facets.DocumentDate),
    Used.Due || HasDays(facets.Due),
    Used.Expires || HasDays(facets.Expires));

  private static bool HasDays(IReadOnlyList<FacetDayChoice>? choices) =>
    choices?.Any(c => c.Count > 0 && c.Choice != DayChoiceNames.None) == true;

  private void OnWorkFilterChanged(object? sender, EventArgs e)
  {
    // All of them: the quick filters and the chips read the new state, and a filter that is on always shows.
    OnPropertyChanged(string.Empty);
    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  partial void OnRoutedToMeChanged(bool value)
  {
    OnPropertyChanged(nameof(IsRoutedToMeEnabled));
    AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
  }

  private void OnMetadataOptionChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(MetadataFilterOption.State) || _unpickingTags)
    {
      return;
    }

    if (!_rebuildingOptions && sender is MetadataFilterOption { IsSelected: true } picked)
    {
      UnpickOtherTags(picked);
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

  // Tags and "No tags" together match nothing, so picking one side turns the other off. Left-out tags stay.
  private void UnpickOtherTags(MetadataFilterOption picked)
  {
    IEnumerable<MetadataFilterOption> others = picked == NoTags ? _allTagOptions : _allTagOptions.Contains(picked) ? [NoTags] : [];
    _unpickingTags = true;
    try
    {
      foreach (MetadataFilterOption other in others)
      {
        other.IsSelected = false;
      }
    }
    finally
    {
      _unpickingTags = false;
    }
  }

  // The switch changes the results only while tags are picked.
  partial void OnMatchAllTagsChanged(bool value)
  {
    if (_allTagOptions.Any(o => o.IsSelected))
    {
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
    if (e.PropertyName == nameof(SearchFileTypeOption.State))
    {
      OnPropertyChanged(nameof(ActiveCount));
      OnPropertyChanged(nameof(Label));
      OnPropertyChanged(nameof(HasActiveFilters));
      AppliesAtOnceChanged?.Invoke(this, EventArgs.Empty);
    }
  }
}