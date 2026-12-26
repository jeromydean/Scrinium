using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The "+ Add" tag picker shared by the inspector, the upload strip and bulk Tag (POC-5, decision 11): the offered
/// tags matching the typed text (case ignored), and as its last entry, never the first, <b>Create "…"</b>, offered
/// only when no known tag has that exact name (case ignored). Enter adds the first match and never creates. Creating
/// shows the palette with the colour the fewest active tags use chosen, and says that tag names are visible to
/// everyone. A picked or created tag goes to the host's callback; a name an archived tag has is refused with a
/// message.
/// </summary>
public sealed partial class TagPickerViewModel : ObservableObject
{
  /// <summary>The line shown while creating a tag.</summary>
  public const string VisibleToEveryoneNote = "Tag names are visible to everyone";

  /// <summary>Shown when the typed name belongs to an archived tag.</summary>
  public const string ArchivedNameMessage = "A tag with this name is archived; a Records manager can restore it in Settings → Tags";

  private readonly IScriniumApiClient _apiClient;
  private readonly Func<TagSummary, Task> _picked;
  private readonly Func<Task>? _created;
  private readonly Func<Task>? _emptyCommit;
  private List<TagSummary> _offered = [];
  private List<TagSummary> _known = [];

  /// <summary>Creates an empty picker.</summary>
  /// <param name="apiClient">Creates tags.</param>
  /// <param name="picked">Called with the tag picked or created.</param>
  /// <param name="created">Called after a new tag was created (e.g. to refresh <see cref="MetadataLists"/>); <c>null</c> for nothing.</param>
  /// <param name="emptyCommit">What Enter does in an empty text box (UI-31); <c>null</c>: it picks the first match.</param>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> or <paramref name="picked"/> is null.</exception>
  public TagPickerViewModel(IScriniumApiClient apiClient, Func<TagSummary, Task> picked, Func<Task>? created = null, Func<Task>? emptyCommit = null)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(picked);
    _apiClient = apiClient;
    _picked = picked;
    _created = created;
    _emptyCommit = emptyCommit;
    NewTagColor = TagPalette.All[0];
  }

  /// <summary>Raised when <see cref="FilterText"/> changed (bulk Tag filters its own list by it).</summary>
  public event EventHandler? FilterChanged;

  /// <summary>The offered Tags matching <see cref="FilterText"/>, by name.</summary>
  public ObservableCollection<TagSummary> Matches { get; } = [];

  /// <summary>
  /// The offered Access tags matching <see cref="FilterText"/>, by name (POC-5b): listed with their shield under a
  /// separator after the Tags. Create "…" never makes one.
  /// </summary>
  public ObservableCollection<TagSummary> AccessMatches { get; } = [];

  /// <summary><c>true</c> when an Access tag matches (the separator and its list show).</summary>
  public bool HasAccessMatches => AccessMatches.Count > 0;

  /// <summary>The text typed to find or name a tag.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsCreateOffered), nameof(CreateEntryText), nameof(NewTagName))]
  public partial string FilterText { get; set; } = string.Empty;

  /// <summary>Whether the user may create a tag here.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsCreateOffered), nameof(HasNothingToShow))]
  public partial bool CanCreate { get; private set; }

  /// <summary><c>true</c> while the colour choice for a new tag shows.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsCreateOffered), nameof(HasNothingToShow))]
  public partial bool IsCreating { get; private set; }

  /// <summary>The colour the new tag gets.</summary>
  [ObservableProperty]
  public partial TagSwatch NewTagColor { get; set; }

  /// <summary>Why the last create failed, or <c>null</c>; announced to screen readers.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasMessage))]
  public partial string? Message { get; private set; }

  /// <summary><c>true</c> when <see cref="Message"/> is set.</summary>
  public bool HasMessage => Message is not null;

  /// <summary><c>true</c> while a tag is being created.</summary>
  [ObservableProperty]
  public partial bool IsBusy { get; private set; }

  /// <summary>The palette, for the colour swatches.</summary>
  public IReadOnlyList<TagSwatch> Swatches { get; } = TagPalette.All;

  /// <summary>The trimmed text, the name a new tag would get.</summary>
  public string NewTagName => FilterText.Trim();

  /// <summary>Whether the create entry shows: allowed, a name typed, and no known tag has it (case ignored).</summary>
  public bool IsCreateOffered =>
    CanCreate && !IsCreating && NewTagName.Length > 0 && !_known.Concat(_offered).Any(t => string.Equals(t.Name, NewTagName, StringComparison.OrdinalIgnoreCase));

  /// <summary>The create entry's text, e.g. Create “Intake”.</summary>
  public string CreateEntryText => string.Concat("Create \u201C", NewTagName, "\u201D");

  /// <summary><c>true</c> when nothing matches and nothing can be created.</summary>
  public bool HasNothingToShow => Matches.Count == 0 && AccessMatches.Count == 0 && !IsCreateOffered && !IsCreating;

  /// <summary>
  /// Returns the colour for a new tag: the palette colour the fewest of <paramref name="activeTags"/> use (archived
  /// ones don't count), the first in palette order on a tie.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="activeTags"/> is null.</exception>
  public static TagSwatch DefaultColor(IEnumerable<TagSummary> activeTags)
  {
    ArgumentNullException.ThrowIfNull(activeTags);
    Dictionary<string, int> uses = activeTags.Where(t => !t.Archived).GroupBy(t => TagPalette.Find(t.Color).Name).ToDictionary(g => g.Key, g => g.Count());
    return TagPalette.All.MinBy(s => uses.GetValueOrDefault(s.Name)) ?? TagPalette.All[0];
  }

  /// <summary>Starts over with the tags to offer and the tags whose names count as taken.</summary>
  /// <param name="offered">The tags the picker offers (not those already chosen).</param>
  /// <param name="known">Every tag known (archived ones included), for the create entry and the default colour.</param>
  /// <param name="canCreate">Whether the create entry may show.</param>
  /// <exception cref="ArgumentNullException"><paramref name="offered"/> or <paramref name="known"/> is null.</exception>
  public void Reset(IEnumerable<TagSummary> offered, IEnumerable<TagSummary> known, bool canCreate)
  {
    ArgumentNullException.ThrowIfNull(offered);
    ArgumentNullException.ThrowIfNull(known);
    _offered = offered.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    _known = known.ToList();
    CanCreate = canCreate;
    IsCreating = false;
    Message = null;
    FilterText = string.Empty;
    RefreshMatches();
  }

  /// <summary>Picks a tag from the list.</summary>
  [RelayCommand]
  private Task PickAsync(TagSummary? tag) => tag is null ? Task.CompletedTask : _picked(tag);

  /// <summary>
  /// Enter in the text box: picks the first match (a Tag before an Access tag); never creates. In an empty box it does
  /// what the host asked for instead, if anything (UI-31).
  /// </summary>
  [RelayCommand]
  private Task CommitAsync() =>
    _emptyCommit is not null && NewTagName.Length == 0 ? _emptyCommit() :
    Matches.Count > 0 ? _picked(Matches[0]) : AccessMatches.Count > 0 ? _picked(AccessMatches[0]) : Task.CompletedTask;

  /// <summary>The create entry: shows the colour choice with the least used colour chosen.</summary>
  [RelayCommand]
  private void BeginCreate()
  {
    if (!IsCreateOffered)
    {
      return;
    }

    NewTagColor = DefaultColor(_known.Concat(_offered).DistinctBy(t => t.Id));
    Message = null;
    IsCreating = true;
  }

  /// <summary>Picks a swatch for the new tag.</summary>
  [RelayCommand]
  private void ChooseColor(TagSwatch? swatch)
  {
    if (swatch is not null)
    {
      NewTagColor = swatch;
    }
  }

  /// <summary>Leaves the colour choice without creating.</summary>
  [RelayCommand]
  private void CancelCreate() => IsCreating = false;

  /// <summary>
  /// Creates the tag and hands it to the host. A 409 with an active tag hands that tag over instead; with an
  /// archived one it says so.
  /// </summary>
  [RelayCommand]
  private async Task ConfirmCreateAsync()
  {
    string name = NewTagName;
    if (!CanCreate || name.Length == 0 || IsBusy)
    {
      return;
    }

    IsBusy = true;
    try
    {
      TagCreated? answer = await _apiClient.CreateTagAsync(name, NewTagColor.Name, CancellationToken.None);
      if (answer is null)
      {
        // A mocked client without an answer gives null.
        return;
      }

      if (answer.AlreadyExisted && answer.Tag.Archived)
      {
        Message = ArchivedNameMessage;
        return;
      }

      IsCreating = false;
      if (!answer.AlreadyExisted && _created is not null)
      {
        await _created();
      }

      await _picked(answer.Tag);
    }
    catch (ScriniumApiException ex)
    {
      Message = ex.Message;
    }
    finally
    {
      IsBusy = false;
    }
  }

  partial void OnFilterTextChanged(string value)
  {
    IsCreating = false;
    Message = null;
    RefreshMatches();
    FilterChanged?.Invoke(this, EventArgs.Empty);
  }

  private void RefreshMatches()
  {
    string filter = NewTagName;
    Matches.Clear();
    AccessMatches.Clear();
    foreach (TagSummary tag in _offered.Where(t => t.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
    {
      (tag.IsAccess ? AccessMatches : Matches).Add(tag);
    }

    OnPropertyChanged(nameof(HasAccessMatches));
    OnPropertyChanged(nameof(IsCreateOffered));
    OnPropertyChanged(nameof(HasNothingToShow));
  }
}