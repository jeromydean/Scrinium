using System.Collections.Specialized;
using System.ComponentModel;
using Dock.Model.Core;
using Dock.Model.Core.Events;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Documents;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// Keeps the dock in step with the open documents (DOCK-1). The client's
/// <see cref="DocumentWorkspaceViewModel"/> is the source of truth: a document it opens gets a tab, a
/// document it closes loses its tab, and the tab of its active document (or the search tab) is made
/// active. The other way round, a tab activated or closed in the dock (a click, its ×) activates or
/// closes the document in the workspace.
/// </summary>
public sealed class DockWorkspaceSync
{
  private readonly ScriniumDockFactory _factory;
  private readonly DocumentWorkspaceViewModel _workspace;
  private readonly Func<DocumentViewModel, DocumentTabView> _createView;
  private readonly Dictionary<DocumentViewModel, DocumentTab> _tabs = new();

  // True while this class changes the dock, so the dock's events about it aren't sent back.
  private bool _updatingDock;

  /// <param name="factory">The dock, its layout already initialized.</param>
  /// <param name="workspace">The open documents.</param>
  /// <param name="createView">Creates a document's view the first time its tab is shown.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DockWorkspaceSync(ScriniumDockFactory factory, DocumentWorkspaceViewModel workspace, Func<DocumentViewModel, DocumentTabView> createView)
  {
    ArgumentNullException.ThrowIfNull(factory);
    ArgumentNullException.ThrowIfNull(workspace);
    ArgumentNullException.ThrowIfNull(createView);
    _factory = factory;
    _workspace = workspace;
    _createView = createView;

    foreach (DocumentViewModel document in workspace.Documents)
    {
      AddTab(document);
    }

    ShowActive();
    _workspace.Documents.CollectionChanged += OnDocumentsChanged;
    _workspace.PropertyChanged += OnWorkspacePropertyChanged;
    _factory.ActiveDockableChanged += OnDockActiveDockableChanged;
    _factory.FocusedDockableChanged += OnDockFocusedDockableChanged;
    _factory.TabClosed += OnTabClosed;
  }

  /// <summary>Returns the tab of an open document, or <c>null</c>.</summary>
  public DocumentTab? TabOf(DocumentViewModel document) => _tabs.GetValueOrDefault(document);

  /// <summary>Stops following the workspace and the dock.</summary>
  public void Detach()
  {
    _workspace.Documents.CollectionChanged -= OnDocumentsChanged;
    _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
    _factory.ActiveDockableChanged -= OnDockActiveDockableChanged;
    _factory.FocusedDockableChanged -= OnDockFocusedDockableChanged;
    _factory.TabClosed -= OnTabClosed;
  }

  private void OnDocumentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
  {
    // Whatever the change, make the tabs match the documents: close tabs of documents that left,
    // add tabs for documents that came.
    foreach (DocumentViewModel gone in _tabs.Keys.Where(d => !_workspace.Documents.Contains(d)).ToList())
    {
      RemoveTab(gone);
    }

    foreach (DocumentViewModel document in _workspace.Documents.Where(d => !_tabs.ContainsKey(d)).ToList())
    {
      AddTab(document);
    }
  }

  private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentWorkspaceViewModel.ActiveDocument))
    {
      ShowActive();
    }
  }

  private void AddTab(DocumentViewModel document)
  {
    DocumentTab tab = new(document, _createView);
    _tabs[document] = tab;
    IDock target = ActiveTabDock() ?? _factory.Documents;
    Change(() => _factory.AddDockable(target, tab));
  }

  private void RemoveTab(DocumentViewModel document)
  {
    DocumentTab tab = _tabs[document];
    _tabs.Remove(document);
    if (tab.Owner is IDock owner && owner.VisibleDockables?.Contains(tab) == true)
    {
      // Releases the web view through ScriniumDockFactory.OnDockableClosed.
      Change(() => _factory.CloseDockable(tab));
    }
    else
    {
      _ = tab.ReleaseAsync();
    }
  }

  private void ShowActive()
  {
    IDockable? dockable = _workspace.ActiveDocument is { } document ? _tabs.GetValueOrDefault(document) : _factory.Search;
    if (dockable is null)
    {
      return;
    }

    Change(() =>
    {
      _factory.SetActiveDockable(dockable);
      if (dockable.Owner is IDock owner)
      {
        _factory.SetFocusedDockable(owner, dockable);
      }
    });
  }

  // The document dock of the active document tab: new tabs open next to it. Null when the search tab
  // is active or the active tab lives in another window.
  private IDock? ActiveTabDock()
  {
    if (_workspace.ActiveDocument is not { } active || !_tabs.TryGetValue(active, out DocumentTab? tab))
    {
      return null;
    }

    return tab.Owner is IDock owner && _factory.FindRoot(owner, _ => true) == _factory.FindRoot(_factory.Documents, _ => true) ? owner : null;
  }

  private void OnDockActiveDockableChanged(object? sender, ActiveDockableChangedEventArgs e) => FollowDock(e.Dockable);

  private void OnDockFocusedDockableChanged(object? sender, FocusedDockableChangedEventArgs e) => FollowDock(e.Dockable);

  private void FollowDock(IDockable? dockable)
  {
    // While a tab closes, Dock activates a neighbour of its choosing; the workspace picks the
    // neighbour when the close reaches it (OnTabClosed), and the dock then shows that one.
    if (_updatingDock || _factory.ClosingTab is not null)
    {
      return;
    }

    if (dockable is SearchDocument)
    {
      _workspace.ActivateSearch();
    }
    else if (dockable is DocumentTab tab && _tabs.ContainsKey(tab.Document))
    {
      _workspace.Activate(tab.Document);
    }
  }

  private void OnTabClosed(object? sender, DocumentTab tab)
  {
    if (_updatingDock || !_tabs.ContainsKey(tab.Document))
    {
      return;
    }

    // Closed in the dock (its ×): the workspace closes the document, which removes it from _tabs.
    _tabs.Remove(tab.Document);
    _workspace.Close(tab.Document);
    ShowActive();
  }

  private void Change(Action change)
  {
    bool wasUpdating = _updatingDock;
    _updatingDock = true;
    try
    {
      change();
    }
    finally
    {
      _updatingDock = wasUpdating;
    }
  }
}