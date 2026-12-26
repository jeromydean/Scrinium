using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The open documents (DOCK-1): one <see cref="DocumentViewModel"/> per open bundle, in the order they
/// were opened, and which tab is active: a document, or the search (<see cref="ActiveDocument"/> is
/// <c>null</c>). It knows nothing about the docking library: the desktop app mirrors it into its
/// dock and reports back tabs closed or activated there, so this class stays the source of truth.
/// Where a tab goes (side by side, a window of its own; UI-19) is asked for through
/// <see cref="PlacementRequested"/>, and the dock tells each document whether it is shown
/// (<see cref="DocumentViewModel.IsShown"/>), which drives linked paging.
/// </summary>
public sealed partial class DocumentWorkspaceViewModel : ObservableObject
{
  private readonly IScriniumApiClient _apiClient;
  private readonly LocalPreferencesService _preferences;

  // The document that was active last, so "Open" can go back to it after the search tab was shown.
  private DocumentViewModel? _lastActiveDocument;

  // The document the beside pane shows as the narrow search's preview (UI-19), until it is used.
  private DocumentViewModel? _previewDocument;

  // True while one document's new pin is saved and given to the others, so they don't pass it on again.
  private bool _sharingPin;

  /// <param name="apiClient">The API client the documents load their pages with.</param>
  /// <param name="preferences">The person's preferences: the zoom new documents start at (PREF-1) and which panels are pinned (UI-38).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentWorkspaceViewModel(IScriniumApiClient apiClient, LocalPreferencesService preferences)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(preferences);
    _apiClient = apiClient;
    _preferences = preferences;
    preferences.Changed += OnPreferencesChanged;
  }

  // Reset to defaults on the Preferences screen resets the pins too (UI-38).
  private void OnPreferencesChanged(object? sender, LocalPreferencesChangedEventArgs e)
  {
    if (_sharingPin)
    {
      return;
    }

    foreach (DocumentViewModel document in Documents)
    {
      if (e.Current.PageStripPinned != e.Previous.PageStripPinned)
      {
        document.PagesPanel.Restore(e.Current.PageStripPinned);
      }

      if (e.Current.InspectorPinned != e.Previous.InspectorPinned)
      {
        document.DetailsPanel.Restore(e.Current.InspectorPinned);
      }
    }
  }

  /// <summary>The open documents, in the order they were opened.</summary>
  public ObservableCollection<DocumentViewModel> Documents { get; } = [];

  /// <summary>The active document, or <c>null</c> while the search tab is active.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSearchActive))]
  public partial DocumentViewModel? ActiveDocument { get; private set; }

  /// <summary><c>true</c> while the search tab is active.</summary>
  public bool IsSearchActive => ActiveDocument is null;

  // An activated document reloads its title, type and tags (POC-5: nothing polls).
  // The document that is left closes its flyouts (UI-38).
  partial void OnActiveDocumentChanged(DocumentViewModel? oldValue, DocumentViewModel? newValue)
  {
    oldValue?.CloseFlyouts();
    newValue?.Inspector.RefreshProperties();
  }

  /// <summary>
  /// Raised when the person clicked in a document's page (UI-38). The page is a native web view, so the window sees no
  /// such click; the search closes its filter flyout on it.
  /// </summary>
  public event EventHandler? PagePressed;

  /// <summary>A click in any document's page: closes the flyouts of all documents and raises <see cref="PagePressed"/>.</summary>
  public void ReportPagePressed()
  {
    DismissFlyouts();
    PagePressed?.Invoke(this, EventArgs.Empty);
  }

  /// <summary>A click elsewhere: closes every document's flyout, except Details with an unfinished edit (<see cref="DocumentViewModel.DismissFlyouts"/>).</summary>
  public void DismissFlyouts()
  {
    foreach (DocumentViewModel document in Documents)
    {
      document.DismissFlyouts();
    }
  }

  /// <summary>Closes every document's flyout (Escape, or another screen is shown).</summary>
  /// <returns><c>true</c> when a flyout was closed.</returns>
  public bool CloseFlyouts()
  {
    bool closed = false;
    foreach (DocumentViewModel document in Documents)
    {
      closed |= document.CloseFlyouts();
    }

    return closed;
  }

  private void OnTagFilterRequested(object? sender, Metadata.TagChipItem tag) => TagFilterRequested?.Invoke(this, tag);

  private void OnFilterRequested(object? sender, FilterLink link) => FilterRequested?.Invoke(this, link);

  private void OnTagCreated(object? sender, EventArgs e) => TagCreated?.Invoke(this, EventArgs.Empty);

  private void OnPropertiesSaved(object? sender, BundleProperties saved)
  {
    if (sender is DocumentPropertiesViewModel properties)
    {
      PropertiesSaved?.Invoke(this, new SavedProperties(properties.BundleId, saved));
    }
  }

  /// <summary>Raised when a change in a document's Details was saved (WORK-1): the search's rows and filters follow.</summary>
  public event EventHandler<SavedProperties>? PropertiesSaved;

  // The user removed an Access tag and can no longer see the document (POC-5b, choice 9): its tab closes.
  private void OnHandedOn(object? sender, EventArgs e)
  {
    DocumentViewModel? document = Documents.FirstOrDefault(d => ReferenceEquals(d.Inspector.Properties, sender));
    if (document is null)
    {
      return;
    }

    string title = document.FullTitle;
    Close(document);
    DocumentHandedOn?.Invoke(this, title);
  }

  /// <summary>
  /// Raised with the document's title after the user handed a document on so that they can no longer see it
  /// (POC-5b): its tab was closed; the status bar says so.
  /// </summary>
  public event EventHandler<string>? DocumentHandedOn;

  /// <summary>Raised when a tag was created from a document's inspector (POC-5): the app's tag lists should reload.</summary>
  public event EventHandler? TagCreated;

  /// <summary><c>true</c> while at least one document is open.</summary>
  public bool HasDocuments => Documents.Count > 0;

  /// <summary>How many documents are open (the rail's Open badge, UI-18).</summary>
  public int DocumentCount => Documents.Count;

  /// <summary>
  /// <c>true</c> while the main window has a beside pane (UI-19). Set by the desktop app's dock; a
  /// narrow search then shows the clicked result there (<see cref="PreviewAsync"/>).
  /// </summary>
  [ObservableProperty]
  public partial bool HasBesidePane { get; set; }

  /// <summary>The document shown as the narrow search's preview, until it is used; <c>null</c> for none.</summary>
  public DocumentViewModel? PreviewDocument =>
    _previewDocument is not null && Documents.Contains(_previewDocument) ? _previewDocument : null;

  /// <summary>How many documents are shown, each the selected tab of a pane (UI-19).</summary>
  public int ShownDocumentCount => Documents.Count(d => d.IsShown);

  /// <summary>
  /// Asks the dock to put a document's tab somewhere (UI-19). For a document being opened it is
  /// raised before the document is added to <see cref="Documents"/>.
  /// </summary>
  public event EventHandler<DocumentPlacementEventArgs>? PlacementRequested;

  /// <summary>Raised when a tag chip in a document's inspector was clicked: Search should open filtered by the tag (POC-5).</summary>
  public event EventHandler<Metadata.TagChipItem>? TagFilterRequested;

  /// <summary>Raised when a document type, author or uploader in a document's inspector was clicked: Search should filter by it (UI-46).</summary>
  public event EventHandler<FilterLink>? FilterRequested;

  /// <summary>The last active document that is still open, or <c>null</c> when none is open.</summary>
  public DocumentViewModel? LastActiveDocument =>
    _lastActiveDocument is not null && Documents.Contains(_lastActiveDocument)
      ? _lastActiveDocument
      : Documents.LastOrDefault();

  /// <summary>
  /// Opens a bundle at one of its sheets and makes it the active tab. A bundle that is already open
  /// is activated and goes to that sheet instead of opening a second tab.
  /// </summary>
  /// <param name="bundleId">The bundle.</param>
  /// <param name="sheetId">The sheet to show.</param>
  /// <param name="findQuery">The search it is opened from, for find in the document; <c>null</c> for none.</param>
  /// <param name="placement">
  /// Where its tab goes (UI-19). An open document's tab is moved there, except for
  /// <see cref="DocumentPlacement.Active"/>, which leaves it where it is.
  /// </param>
  /// <returns>A task that completes when the page is shown (see <see cref="DocumentViewModel.OpenAsync"/>).</returns>
  public Task OpenAsync(Guid bundleId, Guid sheetId, string? findQuery = null, DocumentPlacement placement = DocumentPlacement.Active)
  {
    DocumentViewModel? document = Documents.FirstOrDefault(d => d.BundleId == bundleId);
    if (document is null)
    {
      document = Add(bundleId, placement, activate: true);
    }
    else if (placement != DocumentPlacement.Active)
    {
      PlacementRequested?.Invoke(this, new DocumentPlacementEventArgs(document, placement));
    }

    if (ReferenceEquals(document, _previewDocument))
    {
      // Opened on purpose: no longer a preview.
      _previewDocument = null;
    }

    Activate(document);
    return document.OpenAsync(sheetId, findQuery);
  }

  /// <summary>
  /// Shows a search result in the beside pane as the narrow search's preview (UI-19), without making
  /// it the active tab, so the results keep the keyboard. The previous preview is closed unless it
  /// was used since (activated or opened on purpose). A bundle that is already open goes to the
  /// beside pane and stays open. Nothing happens while there is no beside pane.
  /// </summary>
  /// <param name="bundleId">The result's bundle.</param>
  /// <param name="sheetId">The result's sheet.</param>
  /// <param name="findQuery">The search, for find in the document; <c>null</c> for none.</param>
  /// <returns>A task that completes when the page is shown.</returns>
  public Task PreviewAsync(Guid bundleId, Guid sheetId, string? findQuery = null)
  {
    if (!HasBesidePane)
    {
      return Task.CompletedTask;
    }

    DocumentViewModel? document = Documents.FirstOrDefault(d => d.BundleId == bundleId);
    if (document is not null)
    {
      PlacementRequested?.Invoke(this, new DocumentPlacementEventArgs(document, DocumentPlacement.Beside, activate: false));
      return document.OpenAsync(sheetId, findQuery);
    }

    if (PreviewDocument is { } previous)
    {
      Close(previous);
    }

    document = Add(bundleId, DocumentPlacement.Beside, activate: false);
    _previewDocument = document;
    return document.OpenAsync(sheetId, findQuery);
  }

  // A new document: its placement is asked for first, so its tab is created where it belongs.
  private DocumentViewModel Add(Guid bundleId, DocumentPlacement placement, bool activate)
  {
    DocumentViewModel document = new(_apiClient, bundleId, ZoomOption.For(_preferences.Current.DefaultZoom));
    document.PagesPanel.Restore(_preferences.Current.PageStripPinned);
    document.DetailsPanel.Restore(_preferences.Current.InspectorPinned);
    document.PagesPanel.PropertyChanged += OnPagesPanelChanged;
    document.DetailsPanel.PropertyChanged += OnDetailsPanelChanged;
    PlacementRequested?.Invoke(this, new DocumentPlacementEventArgs(document, placement, activate));
    document.PageFlipped += OnPageFlipped;
    document.PropertyChanged += OnDocumentPropertyChanged;
    document.Inspector.Properties.TagFilterRequested += OnTagFilterRequested;
    document.Inspector.FilterRequested += OnFilterRequested;
    document.Inspector.Properties.TagCreated += OnTagCreated;
    document.Inspector.Properties.HandedOn += OnHandedOn;
    document.Inspector.Properties.PropertiesSaved += OnPropertiesSaved;
    Documents.Add(document);
    OnPropertyChanged(nameof(HasDocuments));
    OnPropertyChanged(nameof(DocumentCount));
    return document;
  }

  /// <summary>
  /// Moves an open document's tab (the tab menu, UI-19) and activates it. A document that isn't open
  /// changes nothing.
  /// </summary>
  /// <param name="document">The document.</param>
  /// <param name="placement">Where its tab goes.</param>
  public void Place(DocumentViewModel? document, DocumentPlacement placement)
  {
    if (document is null || !Documents.Contains(document))
    {
      return;
    }

    PlacementRequested?.Invoke(this, new DocumentPlacementEventArgs(document, placement));
    Activate(document);
  }

  /// <summary>Moves a document's tab to the beside pane (the tab menu's Move beside).</summary>
  [RelayCommand]
  public void MoveBeside(DocumentViewModel? document) => Place(document, DocumentPlacement.Beside);

  /// <summary>Moves a document's tab to the main pane (Move to the main pane, Move to main window).</summary>
  [RelayCommand]
  public void MoveToMain(DocumentViewModel? document) => Place(document, DocumentPlacement.Main);

  /// <summary>Moves a document's tab into a window of its own (Move to new window).</summary>
  [RelayCommand]
  public void MoveToNewWindow(DocumentViewModel? document) => Place(document, DocumentPlacement.NewWindow);

  /// <summary>Closes every document except one (the tab menu's Close others); the search tab stays.</summary>
  /// <param name="document">The document to keep.</param>
  [RelayCommand]
  public void CloseOthers(DocumentViewModel? document)
  {
    if (document is null || !Documents.Contains(document))
    {
      return;
    }

    foreach (DocumentViewModel other in Documents.Where(d => !ReferenceEquals(d, document)).ToList())
    {
      Close(other);
    }

    Activate(document);
  }

  /// <summary>
  /// Makes an open document the active tab. A document that isn't open (e.g. closed meanwhile) changes nothing.
  /// </summary>
  /// <param name="document">The document.</param>
  /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
  public void Activate(DocumentViewModel document)
  {
    ArgumentNullException.ThrowIfNull(document);
    if (Documents.Contains(document))
    {
      if (ReferenceEquals(document, _previewDocument))
      {
        // Used: the next preview leaves it open.
        _previewDocument = null;
      }

      _lastActiveDocument = document;
      ActiveDocument = document;
    }
  }

  /// <summary>Makes the search tab active; the documents stay open.</summary>
  [RelayCommand]
  public void ActivateSearch()
  {
    ActiveDocument = null;
  }

  /// <summary>Activates the last active document (the rail's Open); nothing while none is open.</summary>
  [RelayCommand]
  public void ActivateLastDocument()
  {
    if (LastActiveDocument is { } document)
    {
      Activate(document);
    }
  }

  /// <summary>Activates the tab after the active one, the search tab first, wrapping around (Ctrl+Tab).</summary>
  [RelayCommand]
  public void ActivateNext() => Step(1);

  /// <summary>Activates the tab before the active one, wrapping around (Ctrl+Shift+Tab).</summary>
  [RelayCommand]
  public void ActivatePrevious() => Step(-1);

  /// <summary>
  /// Closes a document: cancels what it still loads and removes it. When it was active, the document
  /// after it becomes active, else the one before it, else the search tab. A document that isn't open
  /// changes nothing.
  /// </summary>
  /// <param name="document">The document.</param>
  [RelayCommand]
  public void Close(DocumentViewModel? document)
  {
    if (document is null)
    {
      return;
    }

    int index = Documents.IndexOf(document);
    if (index < 0)
    {
      return;
    }

    bool wasActive = ReferenceEquals(ActiveDocument, document);
    document.PageFlipped -= OnPageFlipped;
    document.PropertyChanged -= OnDocumentPropertyChanged;
    document.PagesPanel.PropertyChanged -= OnPagesPanelChanged;
    document.DetailsPanel.PropertyChanged -= OnDetailsPanelChanged;
    document.CloseFlyouts();
    document.Inspector.Properties.TagFilterRequested -= OnTagFilterRequested;
    document.Inspector.FilterRequested -= OnFilterRequested;
    document.Inspector.Properties.TagCreated -= OnTagCreated;
    document.Inspector.Properties.HandedOn -= OnHandedOn;
    document.Inspector.Properties.PropertiesSaved -= OnPropertiesSaved;
    Documents.RemoveAt(index);
    document.Dispose();
    RefreshCanLinkPages();
    if (ReferenceEquals(_lastActiveDocument, document))
    {
      _lastActiveDocument = null;
    }

    OnPropertyChanged(nameof(HasDocuments));
    OnPropertyChanged(nameof(DocumentCount));
    if (!wasActive)
    {
      return;
    }

    if (Documents.Count == 0)
    {
      ActivateSearch();
    }
    else
    {
      Activate(Documents[Math.Min(index, Documents.Count - 1)]);
    }
  }

  /// <summary>Closes the active document (Ctrl+W); nothing while the search tab is active.</summary>
  [RelayCommand]
  public void CloseActive() => Close(ActiveDocument);

  /// <summary>Closes every document and activates the search tab (sign-out, session end).</summary>
  public void CloseAll()
  {
    ActivateSearch();
    while (Documents.Count > 0)
    {
      Close(Documents[^1]);
    }
  }

  // Linked paging (UI-19): the user moved a document; the other shown, linked ones follow.
  private void OnPageFlipped(object? sender, PageFlippedEventArgs e)
  {
    if (sender is not DocumentViewModel source)
    {
      return;
    }

    LinkedPageState from = StateOf(source);
    foreach (DocumentViewModel other in Documents.Where(d => !ReferenceEquals(d, source)).ToList())
    {
      if (LinkedPaging.TargetIndex(from, e.Delta, StateOf(other)) is int target)
      {
        // The page index changes at once; the page itself arrives in the background, and its fetch
        // reports its own errors on that document.
        _ = other.MoveToAsync(target);
      }
    }
  }

  private static LinkedPageState StateOf(DocumentViewModel document) =>
    new(document.CurrentIndex, document.PageCount, document.IsShown, document.IsPageLinked);

  private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentViewModel.IsShown))
    {
      RefreshCanLinkPages();
      if (sender is DocumentViewModel { IsShown: false } hidden)
      {
        hidden.CloseFlyouts();
      }
    }
  }

  private void OnPagesPanelChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsPinned) && sender is SidePanelState panel)
    {
      SharePin(panel, d => d.PagesPanel, p => p with { PageStripPinned = panel.IsPinned });
    }
  }

  private void OnDetailsPanelChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsPinned) && sender is SidePanelState panel)
    {
      SharePin(panel, d => d.DetailsPanel, p => p with { InspectorPinned = panel.IsPinned });
    }
  }

  // The person pinned or unpinned a panel in one document (UI-38): the others follow (docked open, or closed), and the
  // pin is kept for documents opened later and the next start.
  private void SharePin(SidePanelState changed, Func<DocumentViewModel, SidePanelState> panelOf, Func<LocalPreferences, LocalPreferences> save)
  {
    if (_sharingPin)
    {
      return;
    }

    _sharingPin = true;
    try
    {
      foreach (SidePanelState other in Documents.Select(panelOf).Where(p => !ReferenceEquals(p, changed)))
      {
        other.Restore(changed.IsPinned);
      }

      _preferences.Update(save);
    }
    finally
    {
      _sharingPin = false;
    }
  }

  private void RefreshCanLinkPages()
  {
    int shown = ShownDocumentCount;
    foreach (DocumentViewModel document in Documents)
    {
      document.CanLinkPages = shown >= 2;
    }

    OnPropertyChanged(nameof(ShownDocumentCount));
  }

  // The tabs in order are the search tab (position 0) and then the documents.
  private void Step(int direction)
  {
    int count = Documents.Count + 1;
    int current = ActiveDocument is null ? 0 : Documents.IndexOf(ActiveDocument) + 1;
    int next = ((current + direction) % count + count) % count;
    if (next == 0)
    {
      ActivateSearch();
    }
    else
    {
      Activate(Documents[next - 1]);
    }
  }
}