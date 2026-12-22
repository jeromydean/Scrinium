using System.Collections.Specialized;
using System.ComponentModel;
using Dock.Model.Controls;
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
/// Placements (UI-19): a document opened or moved beside goes to the <em>beside pane</em>, the main
/// window's document dock right of the main pane (created by splitting the main pane when there is
/// none); one opened or moved to a new window floats. After every change in the dock, each document
/// learns whether it is the selected tab of a pane (<see cref="DocumentViewModel.IsShown"/>).
/// </summary>
public sealed class DockWorkspaceSync : ITabMenu
{
  private readonly ScriniumDockFactory _factory;
  private readonly DocumentWorkspaceViewModel _workspace;
  private readonly Func<DocumentViewModel, DocumentTabView> _createView;
  private readonly Dictionary<DocumentViewModel, DocumentTab> _tabs = new();

  // Placements asked for documents that don't have a tab yet: their tab is created there.
  private readonly Dictionary<DocumentViewModel, DocumentPlacementEventArgs> _pendingPlacements = new();

  // The pane Open beside created last; null before the first one.
  private IDock? _beside;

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
    _workspace.PlacementRequested += OnPlacementRequested;
    _factory.ActiveDockableChanged += OnDockActiveDockableChanged;
    _factory.FocusedDockableChanged += OnDockFocusedDockableChanged;
    _factory.TabClosed += OnTabClosed;
    _factory.DockableAdded += OnDockLayoutChanged;
    _factory.DockableRemoved += OnDockLayoutChanged;
    _factory.DockableMoved += OnDockLayoutChanged;
    _factory.WindowOpened += OnDockLayoutChanged;
    _factory.WindowClosed += OnDockLayoutChanged;
    RefreshShown();
  }

  /// <summary>Returns the tab of an open document, or <c>null</c>.</summary>
  public DocumentTab? TabOf(DocumentViewModel document) => _tabs.GetValueOrDefault(document);

  /// <summary>Stops following the workspace and the dock.</summary>
  public void Detach()
  {
    _workspace.Documents.CollectionChanged -= OnDocumentsChanged;
    _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
    _workspace.PlacementRequested -= OnPlacementRequested;
    _factory.ActiveDockableChanged -= OnDockActiveDockableChanged;
    _factory.FocusedDockableChanged -= OnDockFocusedDockableChanged;
    _factory.TabClosed -= OnTabClosed;
    _factory.DockableAdded -= OnDockLayoutChanged;
    _factory.DockableRemoved -= OnDockLayoutChanged;
    _factory.DockableMoved -= OnDockLayoutChanged;
    _factory.WindowOpened -= OnDockLayoutChanged;
    _factory.WindowClosed -= OnDockLayoutChanged;
  }

  /// <summary>
  /// The pane Open beside puts documents in: the one it created, while it is still in the main
  /// window, else another document dock of the main window (e.g. made by dragging a tab to an edge);
  /// <c>null</c> when the main pane is the only one.
  /// </summary>
  public IDock? BesideDock
  {
    get
    {
      if (_beside is not null && IsLive(_beside) && IsInMainWindow(_beside))
      {
        return _beside;
      }

      _beside = DocumentDocksOf(_factory.Root).FirstOrDefault(d => !ReferenceEquals(d, _factory.Documents) && d.VisibleDockables?.Count > 0);
      return _beside;
    }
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
    DocumentTab tab = new(document, _createView) { Menu = this };
    _tabs[document] = tab;
    DocumentPlacement placement = _pendingPlacements.Remove(document, out DocumentPlacementEventArgs? pending) ? pending.Placement : DocumentPlacement.Active;
    Change(() =>
    {
      switch (placement)
      {
        case DocumentPlacement.Main:
          _factory.AddDockable(_factory.Documents, tab);
          break;
        case DocumentPlacement.Beside:
          PutBeside(tab);
          break;
        case DocumentPlacement.NewWindow:
          _factory.AddDockable(_factory.Documents, tab);
          Float(tab);
          break;
        default:
          _factory.AddDockable(ActiveTabDock() ?? _factory.Documents, tab);
          break;
      }
    });
    RefreshShown();
  }

  private void OnPlacementRequested(object? sender, DocumentPlacementEventArgs e)
  {
    if (!_tabs.TryGetValue(e.Document, out DocumentTab? tab))
    {
      _pendingPlacements[e.Document] = e;
      return;
    }

    Change(() =>
    {
      switch (e.Placement)
      {
        case DocumentPlacement.Main when !ReferenceEquals(tab.Owner, _factory.Documents):
          _factory.RemoveDockable(tab, true);
          _factory.AddDockable(_factory.Documents, tab);
          break;
        case DocumentPlacement.Beside when BesideDock is not { } beside || !ReferenceEquals(tab.Owner, beside):
          _factory.RemoveDockable(tab, true);
          PutBeside(tab);
          break;
        case DocumentPlacement.NewWindow when !IsAloneInAWindow(tab):
          Float(tab);
          break;
      }

      // Not activated (the narrow search's preview): the tab is only selected in its pane.
      if (!e.Activate && tab.Owner is IDock owner)
      {
        owner.ActiveDockable = tab;
      }
    });
    RefreshShown();
    ShowActive();
  }

  // Into the beside pane; the first time, the main pane splits and the new right half is the beside pane.
  private void PutBeside(DocumentTab tab)
  {
    if (BesideDock is { } beside)
    {
      _factory.AddDockable(beside, tab);
      beside.ActiveDockable = tab;
      return;
    }

    // SplitToDock wraps a bare dockable in a proportional dock with no tab strip, so the pane is
    // made as a document dock first.
    IDocumentDock pane = ScriniumDockFactory.CreateBesideDock();
    pane.VisibleDockables = _factory.CreateList<IDockable>(tab);
    pane.ActiveDockable = tab;
    _factory.SplitToDock(_factory.Documents, pane, DockOperation.Right);
    _factory.InitDockable(tab, pane);
    _beside = pane;
  }

  // Into a floating window of its own, about 900 × 700, over the main window.
  private void Float(DocumentTab tab)
  {
    if (tab.Owner is IDock owner && owner.VisibleDockables?.Contains(tab) == true)
    {
      _factory.RemoveDockable(tab, true);
    }

    _factory.SplitToWindow(_factory.Root, tab, FloatingWindowOffset, FloatingWindowOffset, FloatingWindowWidth, FloatingWindowHeight);
  }

  /// <summary>A new floating window's width.</summary>
  public const double FloatingWindowWidth = 900;

  /// <summary>A new floating window's height.</summary>
  public const double FloatingWindowHeight = 700;

  // Where a new floating window opens, from the screen's top-left corner.
  private const double FloatingWindowOffset = 120;

  private bool IsAloneInAWindow(DocumentTab tab) =>
    tab.Owner is IDock owner && !IsInMainWindow(owner) && owner.VisibleDockables?.Count == 1;

  private bool IsInMainWindow(IDockable dockable) =>
    ReferenceEquals(_factory.FindRoot(dockable, _ => true), _factory.Root);

  // A dock still hangs in a layout: its owner still lists it.
  private static bool IsLive(IDock dock) =>
    dock.Owner is IDock owner && owner.VisibleDockables?.Contains(dock) == true;

  private static IEnumerable<IDock> DocumentDocksOf(IDock dock)
  {
    foreach (IDockable child in dock.VisibleDockables ?? [])
    {
      if (child is IDocumentDock documents)
      {
        yield return documents;
      }
      else if (child is IDock inner)
      {
        foreach (IDock found in DocumentDocksOf(inner))
        {
          yield return found;
        }
      }
    }
  }

  /// <summary>Where a tab is now: the main pane, another pane of the main window, or a floating window.</summary>
  /// <param name="tab">The tab.</param>
  public TabLocation LocationOf(DocumentTab tab)
  {
    ArgumentNullException.ThrowIfNull(tab);
    return tab.Owner is not IDock owner || ReferenceEquals(owner, _factory.Documents) ? TabLocation.MainPane
      : IsInMainWindow(owner) ? TabLocation.BesidePane
      : TabLocation.FloatingWindow;
  }

  /// <inheritdoc />
  public IReadOnlyList<TabMenuEntry> EntriesFor(DocumentTab tab) =>
    TabMenuEntries.For(LocationOf(tab), _workspace.Documents.Count);

  /// <inheritdoc />
  public void Run(DocumentTab tab, TabMenuAction action)
  {
    ArgumentNullException.ThrowIfNull(tab);
    DocumentViewModel document = tab.Document;
    switch (action)
    {
      case TabMenuAction.MoveBeside:
        _workspace.MoveBeside(document);
        break;
      case TabMenuAction.MoveToMainPane:
      case TabMenuAction.MoveToMainWindow:
        _workspace.MoveToMain(document);
        break;
      case TabMenuAction.MoveToNewWindow:
        _workspace.MoveToNewWindow(document);
        break;
      case TabMenuAction.Close:
        _workspace.Close(document);
        break;
      case TabMenuAction.CloseOthers:
        _workspace.CloseOthers(document);
        break;
    }
  }

  private void OnDockLayoutChanged(object? sender, EventArgs e) => RefreshShown();

  // Tells each document whether it is the selected tab of a pane that is in a layout: the main
  // window's or an open floating window's.
  private void RefreshShown()
  {
    HashSet<IDockable> shown = new(ReferenceEqualityComparer.Instance);
    CollectShown(_factory.Root, shown);
    foreach (IDockWindow window in _factory.Root.Windows ?? [])
    {
      if (window.Layout is { } layout)
      {
        CollectShown(layout, shown);
      }
    }

    foreach ((DocumentViewModel document, DocumentTab tab) in _tabs)
    {
      document.IsShown = shown.Contains(tab);
    }

    _workspace.HasBesidePane = BesideDock is not null;
  }

  private static void CollectShown(IDock dock, HashSet<IDockable> shown)
  {
    if (dock is IDocumentDock && dock.ActiveDockable is { } active)
    {
      shown.Add(active);
    }

    foreach (IDockable child in dock.VisibleDockables ?? [])
    {
      if (child is IDock inner)
      {
        CollectShown(inner, shown);
      }
    }
  }

  private void RemoveTab(DocumentViewModel document)
  {
    DocumentTab tab = _tabs[document];
    _tabs.Remove(document);
    _pendingPlacements.Remove(document);
    document.IsShown = false;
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

    return tab.Owner is IDock owner && IsInMainWindow(owner) ? owner : null;
  }

  private void OnDockActiveDockableChanged(object? sender, ActiveDockableChangedEventArgs e)
  {
    RefreshShown();
    FollowDock(e.Dockable);
  }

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
    tab.Document.IsShown = false;
    _workspace.Close(tab.Document);
    RefreshShown();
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