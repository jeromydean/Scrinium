using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// The main window's dock (DOCK-1): a root holding one horizontal proportional dock with one document
/// dock, whose first document is the search tab. Document tabs are added by
/// <see cref="DockWorkspaceSync"/>. A closed tab frees its page's web view and is reported through
/// <see cref="TabClosed"/>.
/// </summary>
public sealed class ScriniumDockFactory : Factory
{
  /// <summary>The document dock's id.</summary>
  public const string DocumentsDockId = "Documents";

  /// <param name="search">The search tab.</param>
  /// <exception cref="ArgumentNullException"><paramref name="search"/> is null.</exception>
  public ScriniumDockFactory(SearchDocument search)
  {
    ArgumentNullException.ThrowIfNull(search);
    Search = search;
    Documents = new DocumentDock
    {
      Id = DocumentsDockId,
      Title = DocumentsDockId,
      CanCreateDocument = false,
      // It holds the search tab, which never leaves; it must not collapse while being rearranged.
      IsCollapsable = false,
    };
  }

  /// <summary>The search tab.</summary>
  public SearchDocument Search { get; }

  /// <summary>The document dock that holds the search tab; new tabs go here unless another pane is active.</summary>
  public DocumentDock Documents { get; }

  /// <summary>Raised after a document tab was closed (by its ×, a command or <see cref="DockWorkspaceSync"/>).</summary>
  public event EventHandler<DocumentTab>? TabClosed;

  /// <inheritdoc />
  public override IRootDock CreateLayout()
  {
    Documents.VisibleDockables = CreateList<IDockable>(Search);
    Documents.ActiveDockable = Search;
    ProportionalDock main = new()
    {
      Id = "Main",
      Orientation = Orientation.Horizontal,
      VisibleDockables = CreateList<IDockable>(Documents),
      ActiveDockable = Documents,
    };
    IRootDock root = CreateRootDock();
    root.Id = "Root";
    root.VisibleDockables = CreateList<IDockable>(main);
    root.ActiveDockable = main;
    root.DefaultDockable = main;
    return root;
  }

  /// <summary>
  /// The document tab being closed, from the moment Dock starts closing it until <see cref="TabClosed"/>
  /// has been raised; <c>null</c> otherwise. While it is set, Dock activates a neighbour of its own
  /// choosing; <see cref="DockWorkspaceSync"/> ignores that and lets the workspace choose.
  /// </summary>
  public DocumentTab? ClosingTab { get; private set; }

  /// <inheritdoc />
  public override bool OnDockableClosing(IDockable? dockable)
  {
    bool close = base.OnDockableClosing(dockable);
    ClosingTab = close && dockable is DocumentTab tab ? tab : null;
    return close;
  }

  /// <inheritdoc />
  public override void OnDockableClosed(IDockable? dockable)
  {
    base.OnDockableClosed(dockable);
    if (dockable is DocumentTab tab)
    {
      _ = tab.ReleaseAsync();
      try
      {
        TabClosed?.Invoke(this, tab);
      }
      finally
      {
        ClosingTab = null;
      }
    }
  }
}