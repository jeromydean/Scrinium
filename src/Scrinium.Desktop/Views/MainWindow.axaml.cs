using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Dock.Model.Controls;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Storage;
using Scrinium.Desktop.Views.Documents;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The main window: the shell (navigation rail, top bar, status bar, uploads pane) around the dock
/// (DOCK-1), whose first tab is the search screen and whose other tabs are the open documents. Its
/// data context is a <see cref="MainWindowViewModel"/>, which every shell view inherits. The
/// code-behind builds the dock and keeps it in step with the open documents
/// (<see cref="DockWorkspaceSync"/>), turns drops into uploads, shows the drop overlay while files
/// are dragged over the window, handles the window's keys (Ctrl+K search box, Ctrl+W close,
/// Ctrl+Tab and Ctrl+Shift+Tab between tabs), moves the keyboard focus to the active tab, and
/// maximizes the window on screens smaller than its size.
/// </summary>
public sealed partial class MainWindow : Window
{
  // The search screen, created once: the search tab shows it wherever the dock builds the tab.
  private readonly SearchView _searchView = new() { Name = "SearchArea" };

  private Func<NativeWebView?> _pageWebViewFactory = () => new NativeWebView();
  private ScriniumDockFactory? _factory;
  private DockWorkspaceSync? _sync;
  private DocumentWorkspaceViewModel? _observedWorkspace;

  public MainWindow()
  {
    InitializeComponent();
    AddHandler(DragDrop.DragEnterEvent, OnDragOver);
    AddHandler(DragDrop.DragOverEvent, OnDragOver);
    AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
    AddHandler(DragDrop.DropEvent, OnDrop);

    // Tunnel: the window's keys work wherever the focus is, before a focused control can take them.
    AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
  }

  /// <summary>
  /// Creates the web views that draw pages: the preview's and each document's. Returning <c>null</c>
  /// shows a placeholder instead; the headless tests and the live check do that, because WebView2
  /// can't start on their thread. Set it before the window is shown.
  /// </summary>
  public Func<NativeWebView?> PageWebViewFactory
  {
    get => _pageWebViewFactory;
    set
    {
      ArgumentNullException.ThrowIfNull(value);
      _pageWebViewFactory = value;
      _searchView.PreviewWebViewFactory = value;
    }
  }

  /// <summary>The dock's factory, or <c>null</c> before a view model is set.</summary>
  public ScriniumDockFactory? DockFactory => _factory;

  /// <summary>The dock and the open documents' sync, or <c>null</c> before a view model is set.</summary>
  public DockWorkspaceSync? DockSync => _sync;

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  /// <summary>
  /// <c>true</c> when the visible part of a list is within one viewport height of its end, which is
  /// when the next page is loaded.
  /// </summary>
  public static bool IsNearEnd(double offset, double viewport, double extent) =>
    offset + viewport >= extent - viewport;

  /// <summary>
  /// <c>true</c> when a window of <paramref name="windowSize"/> doesn't fit the screen's work area
  /// (both in device-independent pixels), so it opens maximized instead.
  /// </summary>
  public static bool ShouldMaximize(Size windowSize, Size workArea) =>
    windowSize.Width > workArea.Width || windowSize.Height > workArea.Height;

  /// <summary><c>true</c> for the key press that moves the focus to the search box: Ctrl+K.</summary>
  public static bool IsFocusSearchGesture(Key key, KeyModifiers modifiers) =>
    key == Key.K && modifiers == KeyModifiers.Control;

  /// <summary>Returns what a key press does to the tabs (Ctrl+W, Ctrl+Tab, Ctrl+Shift+Tab), if anything.</summary>
  public static TabGesture TabGestureOf(Key key, KeyModifiers modifiers) => (key, modifiers) switch
  {
    (Key.W, KeyModifiers.Control) => TabGesture.CloseActive,
    (Key.F4, KeyModifiers.Control) => TabGesture.CloseActive,
    (Key.Tab, KeyModifiers.Control) => TabGesture.Next,
    (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift) => TabGesture.Previous,
    _ => TabGesture.None,
  };

  protected override void OnOpened(EventArgs e)
  {
    base.OnOpened(e);
    if (Screens.ScreenFromWindow(this) is not { } screen)
    {
      return;
    }

    Size workArea = screen.WorkingArea.Size.ToSize(screen.Scaling);
    if (ShouldMaximize(new Size(Width, Height), workArea))
    {
      WindowState = WindowState.Maximized;
    }
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    TearDownDock();
    if (ViewModel is { } viewModel)
    {
      BuildDock(viewModel);
    }
  }

  protected override void OnClosed(EventArgs e)
  {
    TearDownDock();
    base.OnClosed(e);
  }

  private void BuildDock(MainWindowViewModel viewModel)
  {
    _searchView.DataContext = viewModel;
    ScriniumDockFactory factory = new(new SearchDocument(_searchView, viewModel.Search));
    IRootDock layout = factory.CreateLayout();
    factory.InitLayout(layout);
    DocumentDock.Factory = factory;
    DocumentDock.Layout = layout;
    _factory = factory;
    _sync = new DockWorkspaceSync(factory, viewModel.Documents, document => new DocumentTabView(document, viewModel.Documents, PageWebViewFactory));
    _observedWorkspace = viewModel.Documents;
    _observedWorkspace.PropertyChanged += OnWorkspacePropertyChanged;
  }

  private void TearDownDock()
  {
    if (_observedWorkspace is not null)
    {
      _observedWorkspace.PropertyChanged -= OnWorkspacePropertyChanged;
      _observedWorkspace = null;
    }

    _sync?.Detach();
    _sync = null;
    _factory?.Search.Detach();
    _factory = null;
  }

  private void OnWindowKeyDown(object? sender, KeyEventArgs e)
  {
    if (IsFocusSearchGesture(e.Key, e.KeyModifiers) && TopBarArea.FocusSearchBox())
    {
      e.Handled = true;
      return;
    }

    if (ViewModel is not { } viewModel)
    {
      return;
    }

    switch (TabGestureOf(e.Key, e.KeyModifiers))
    {
      case TabGesture.CloseActive:
        viewModel.Documents.CloseActive();
        e.Handled = true;
        break;
      case TabGesture.Next:
        viewModel.Documents.ActivateNext();
        e.Handled = true;
        break;
      case TabGesture.Previous:
        viewModel.Documents.ActivatePrevious();
        e.Handled = true;
        break;
    }
  }

  private static bool CanTakeDrop(MainWindowViewModel? viewModel, DragEventArgs e) =>
    viewModel is { CanUseDocuments: true } && e.DataTransfer.Contains(DataFormat.File);

  private void OnDragOver(object? sender, DragEventArgs e)
  {
    bool canTake = CanTakeDrop(ViewModel, e);
    e.DragEffects = canTake ? DragDropEffects.Copy : DragDropEffects.None;
    DropOverlay.IsVisible = canTake;
  }

  // Moving between controls raises a leave and then an enter in the same input pass, so the overlay
  // doesn't flicker; leaving the window hides it.
  private void OnDragLeave(object? sender, DragEventArgs e)
  {
    DropOverlay.IsVisible = false;
  }

  // async void: an event handler. Failures reading a file are reported per file by the view model.
  private async void OnDrop(object? sender, DragEventArgs e)
  {
    DropOverlay.IsVisible = false;
    MainWindowViewModel? viewModel = ViewModel;
    if (!CanTakeDrop(viewModel, e) || viewModel is null)
    {
      e.DragEffects = DragDropEffects.None;
      return;
    }

    e.DragEffects = DragDropEffects.Copy;
    IStorageItem[]? items = e.DataTransfer.TryGetFiles();
    IReadOnlyList<IUploadSource> sources = await StorageFileUploadSource.FromItemsAsync(items);
    await viewModel.Upload.UploadFilesCommand.ExecuteAsync(sources);
  }

  // The active tab gets the keyboard focus, so a document's keys flip its pages and the search tab's
  // keys move through the results. The dock may build the tab's content later, so the focus waits
  // until the view is in the window.
  private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(DocumentWorkspaceViewModel.ActiveDocument) || _observedWorkspace is not { } workspace)
    {
      return;
    }

    if (workspace.ActiveDocument is { } document)
    {
      if (_sync?.TabOf(document)?.View is DocumentTabView view)
      {
        FocusWhenShown(view, view.FocusViewer);
      }
    }
    else
    {
      FocusWhenShown(_searchView, _searchView.FocusResults);
    }
  }

  private static void FocusWhenShown(Control view, Action focus)
  {
    if (TopLevel.GetTopLevel(view) is not null)
    {
      Dispatcher.UIThread.Post(focus, DispatcherPriority.Input);
      return;
    }

    void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
      view.AttachedToVisualTree -= OnAttached;
      Dispatcher.UIThread.Post(focus, DispatcherPriority.Input);
    }

    view.AttachedToVisualTree += OnAttached;
  }
}