using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The open documents (DOCK-1): one <see cref="DocumentViewModel"/> per open bundle, in the order they
/// were opened, and which tab is active: a document, or the search (<see cref="ActiveDocument"/> is
/// <c>null</c>). It knows nothing about the docking library: the desktop app mirrors it into its
/// dock and reports back tabs closed or activated there, so this class stays the source of truth.
/// </summary>
public sealed partial class DocumentWorkspaceViewModel : ObservableObject
{
  private readonly IScriniumApiClient _apiClient;

  // The document that was active last, so "Open" can go back to it after the search tab was shown.
  private DocumentViewModel? _lastActiveDocument;

  /// <param name="apiClient">The API client the documents load their pages with.</param>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public DocumentWorkspaceViewModel(IScriniumApiClient apiClient)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
  }

  /// <summary>The open documents, in the order they were opened.</summary>
  public ObservableCollection<DocumentViewModel> Documents { get; } = [];

  /// <summary>The active document, or <c>null</c> while the search tab is active.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSearchActive))]
  public partial DocumentViewModel? ActiveDocument { get; private set; }

  /// <summary><c>true</c> while the search tab is active.</summary>
  public bool IsSearchActive => ActiveDocument is null;

  /// <summary><c>true</c> while at least one document is open.</summary>
  public bool HasDocuments => Documents.Count > 0;

  /// <summary>How many documents are open (the rail's Open badge, UI-18).</summary>
  public int DocumentCount => Documents.Count;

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
  /// <returns>A task that completes when the page is shown (see <see cref="DocumentViewModel.OpenAsync"/>).</returns>
  public Task OpenAsync(Guid bundleId, Guid sheetId, string? findQuery = null)
  {
    DocumentViewModel? document = Documents.FirstOrDefault(d => d.BundleId == bundleId);
    if (document is null)
    {
      document = new DocumentViewModel(_apiClient, bundleId);
      Documents.Add(document);
      OnPropertyChanged(nameof(HasDocuments));
      OnPropertyChanged(nameof(DocumentCount));
    }

    Activate(document);
    return document.OpenAsync(sheetId, findQuery);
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
    Documents.RemoveAt(index);
    document.Dispose();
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