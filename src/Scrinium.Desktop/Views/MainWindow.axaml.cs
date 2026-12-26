using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core.Events;
using Scrinium.Client.Preferences;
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
/// Ctrl+Tab and Ctrl+Shift+Tab between tabs, and those of <see cref="ShellKeys"/>), moves the keyboard focus to the active tab, and
/// maximizes the window on screens smaller than its size. Floating document windows (UI-19) get the
/// app's icon, theme and keys, and a title ending in "· Scrinium"; Escape there (back to the search)
/// brings this window forward. The person's theme (PREF-1) is applied to the whole application as soon as the view
/// model is set, before the window shows, and again on every change.
/// </summary>
public sealed partial class MainWindow : Window
{
  // The search screen, created once: the search tab shows it wherever the dock builds the tab.
  private readonly SearchView _searchView = new() { Name = "SearchArea" };

  private Func<NativeWebView?> _pageWebViewFactory = () => new NativeWebView();
  private ScriniumDockFactory? _factory;
  private DockWorkspaceSync? _sync;
  private DocumentWorkspaceViewModel? _observedWorkspace;

  // The preferences whose theme the application follows (PREF-1); unsubscribed when the window closes.
  private LocalPreferencesService? _observedPreferences;

  // A mouse button is held in this window or a floating one, and the focus move that waits for its
  // release (see FocusWhenShown).
  private bool _pointerPressed;
  private Action? _focusAfterRelease;

  public MainWindow()
  {
    InitializeComponent();
    TopBarArea.GoToResults = GoToResults;
    AddHandler(DragDrop.DragEnterEvent, OnDragOver);
    AddHandler(DragDrop.DragOverEvent, OnDragOver);
    AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
    AddHandler(DragDrop.DropEvent, OnDrop);

    // Tunnel: the window's keys work wherever the focus is, before a focused control can take them.
    AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

    // Bubble: Escape closes a flyout (UI-38) unless the focused control had its own use for the key.
    AddHandler(KeyDownEvent, OnUnhandledKeyDown, RoutingStrategies.Bubble);
    TrackPointer(this);
    ContentArea.SizeChanged += (_, _) => UpdateFilterFlyoutSize();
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

  /// <summary>The suffix of a floating window's title (UI-19).</summary>
  public const string FloatingTitleSuffix = " · Scrinium";

  /// <summary>Returns a floating window's title from its active tab's title (UI-19): "Document 10423 · Scrinium".</summary>
  /// <param name="tabTitle">The active tab's title, or <c>null</c>/blank for none.</param>
  public static string FloatingWindowTitle(string? tabTitle) =>
    string.IsNullOrWhiteSpace(tabTitle) ? FloatingTitleSuffix[3..]
      : tabTitle.EndsWith(FloatingTitleSuffix, StringComparison.Ordinal) ? tabTitle
      : tabTitle + FloatingTitleSuffix;

  private static readonly FuncValueConverter<string?, string> FloatingTitleConverter = new(FloatingWindowTitle);

  /// <summary><c>true</c> for the key press that moves the focus to the search box: Ctrl+K.</summary>
  public static bool IsFocusSearchGesture(Key key, KeyModifiers modifiers) =>
    key == Key.K && modifiers == KeyModifiers.Control;

  /// <summary><c>true</c> for the key press that refreshes the search results (UI-43): F5.</summary>
  public static bool IsRefreshGesture(Key key, KeyModifiers modifiers) =>
    key == Key.F5 && modifiers == KeyModifiers.None;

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
    StopFollowingTheme();
    if (ViewModel is { } viewModel)
    {
      FollowTheme(viewModel.PreferencesService);
      BuildDock(viewModel);
    }

    FollowFilters(ViewModel);
  }

  protected override void OnClosed(EventArgs e)
  {
    TearDownDock();
    StopFollowingTheme();
    FollowFilters(null);
    base.OnClosed(e);
  }

  private void FollowTheme(LocalPreferencesService preferences)
  {
    _observedPreferences = preferences;
    preferences.Changed += OnPreferencesChanged;
    if (Application.Current is { } application)
    {
      AppTheme.Apply(application, preferences.Current.Theme);
    }
  }

  private void StopFollowingTheme()
  {
    if (_observedPreferences is not null)
    {
      _observedPreferences.Changed -= OnPreferencesChanged;
      _observedPreferences = null;
    }
  }

  private void OnPreferencesChanged(object? sender, LocalPreferencesChangedEventArgs e)
  {
    if (e.Current.Theme != e.Previous.Theme && Application.Current is { } application)
    {
      AppTheme.Apply(application, e.Current.Theme);
    }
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
    factory.WindowOpened += OnFloatingWindowOpened;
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
    if (_factory is not null)
    {
      _factory.WindowOpened -= OnFloatingWindowOpened;
    }

    _factory?.Search.Detach();
    _factory = null;
  }

  private void OnWindowKeyDown(object? sender, KeyEventArgs e) => HandleShellKey(e);

  // A floating window's keys: the same as this window's; Ctrl+K and the keys that show something in this window bring it forward first.
  private void OnFloatingWindowKeyDown(object? sender, KeyEventArgs e)
  {
    if (IsFocusSearchGesture(e.Key, e.KeyModifiers) || ShellKeys.FromKey(e.Key, e.KeyModifiers) != ShellAction.None)
    {
      Activate();
    }

    HandleShellKey(e);
  }

  private void OnUnhandledKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None || ViewModel is not { } viewModel)
    {
      return;
    }

    if (CloseFilterFlyout())
    {
      e.Handled = true;
    }
    else if (viewModel.Documents.CloseFlyouts())
    {
      // The focus was outside the document, e.g. in the search box.
      if (viewModel.Documents.ActiveDocument is { } document && _sync?.TabOf(document)?.View is DocumentTabView view)
      {
        view.FocusViewer();
      }

      e.Handled = true;
    }
  }

  private void HandleShellKey(KeyEventArgs e)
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

    // Escape on Home or the Processing screen goes back to the dock as it was (UI-20).
    if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && viewModel.LeaveProcessing())
    {
      e.Handled = true;
      return;
    }

    if (IsRefreshGesture(e.Key, e.KeyModifiers) && viewModel.IsHomeShown)
    {
      viewModel.Home.RefreshCommand.Execute(null);
      e.Handled = true;
      return;
    }

    // Only while the search tab is the active one: not in a document, nor on Processing, Admin or Preferences.
    if (IsRefreshGesture(e.Key, e.KeyModifiers) && viewModel.IsRailSearchActive)
    {
      if (viewModel.Search.RefreshCommand.CanExecute(null))
      {
        viewModel.Search.RefreshCommand.Execute(null);
      }

      e.Handled = true;
      return;
    }

    if (RunShellAction(viewModel, ShellKeys.FromKey(e.Key, e.KeyModifiers)))
    {
      e.Handled = true;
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

  // UI-31. A key whose button is disabled or hidden does nothing, and is still taken. Returns false for a key that isn't
  // one of these, or belongs to the search screen while another one is shown.
  private bool RunShellAction(MainWindowViewModel viewModel, ShellAction action)
  {
    switch (action)
    {
      case ShellAction.Home:
        viewModel.ShowHomeCommand.Execute(null);
        return true;
      case ShellAction.Search:
        viewModel.ShowSearchCommand.Execute(null);
        return true;
      case ShellAction.OpenDocuments:
        if (viewModel.Documents.HasDocuments)
        {
          viewModel.ShowOpenDocumentsCommand.Execute(null);
        }

        return true;
      case ShellAction.Processing:
        viewModel.ShowProcessingCommand.Execute(null);
        return true;
      case ShellAction.Admin:
        viewModel.ShowSettingsCommand.Execute(null);
        return true;
      case ShellAction.Preferences:
        viewModel.ShowPreferencesCommand.Execute(null);
        return true;
      case ShellAction.Upload:
        if (viewModel.CanUseDocuments && viewModel.Upload.PickAndUploadCommand.CanExecute(null))
        {
          viewModel.Upload.PickAndUploadCommand.Execute(null);
        }

        return true;
      case ShellAction.Shortcuts:
        TopBarArea.ShowKeyboardShortcuts();
        return true;
      case ShellAction.Filters:
        ToggleFiltersByKey(viewModel);
        return true;
      case ShellAction.ListView or ShellAction.TableView or ShellAction.GridView or ShellAction.ClearFilters when viewModel.IsRailSearchActive:
        RunSearchScreenAction(viewModel.Search, action);
        return true;
      default:
        return false;
    }
  }

  private static void RunSearchScreenAction(SearchViewModel search, ShellAction action)
  {
    ICommand? command = action switch
    {
      ShellAction.ListView => search.ShowListCommand,
      ShellAction.TableView => search.ShowTableCommand,
      ShellAction.GridView => search.ShowGridCommand,
      ShellAction.ClearFilters => search.ClearFiltersCommand,
      _ => null,
    };
    command?.Execute(null);
  }

  // UI-31: ↓ in the search box. False while no results are on screen, so the key stays with the box.
  private bool GoToResults()
  {
    if (DataContext is not MainWindowViewModel { IsRailSearchActive: true } viewModel || viewModel.Search.Results.Count == 0)
    {
      return false;
    }

    CloseFilterFlyout();
    _searchView.SelectAndFocusResults();
    return true;
  }

  // As the Filters button, but closing moves the focus to the results, as Escape does.
  private void ToggleFiltersByKey(MainWindowViewModel viewModel)
  {
    if (viewModel.Search.Filters.Panel.IsOpen)
    {
      CloseFilterFlyout();
    }
    else if (viewModel.CanUseDocuments)
    {
      viewModel.ShowSearchCommand.Execute(null);
      viewModel.Search.Filters.Panel.IsOpen = true;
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
      // Escape in a floating window goes back to the search, which lives in this window.
      if (!IsActive && IsVisible)
      {
        Activate();
      }

      FocusWhenShown(_searchView, _searchView.FocusResults);
    }
  }

  // Dock opened a floating window (UI-19): the app's icon, theme and keys, and the app's name in its
  // title. The window's data context is its root dock; Dock's own title binding (the focused tab's
  // title) is replaced by one that adds the app's name.
  private void OnFloatingWindowOpened(object? sender, WindowOpenedEventArgs e)
  {
    if (e.Window?.Host is not HostWindow host)
    {
      return;
    }

    host.Icon = Icon;
    host.RequestedThemeVariant = RequestedThemeVariant;
    host.Bind(TitleProperty, new Binding("FocusedDockable.Title") { Converter = FloatingTitleConverter, TargetNullValue = FloatingWindowTitle(null) });
    host.AddHandler(KeyDownEvent, OnFloatingWindowKeyDown, RoutingStrategies.Tunnel);
    host.AddHandler(KeyDownEvent, OnUnhandledKeyDown, RoutingStrategies.Bubble);
    TrackPointer(host);
    host.Closed += OnFloatingWindowClosed;
  }

  private void OnFloatingWindowClosed(object? sender, EventArgs e)
  {
    if (sender is HostWindow host)
    {
      host.RemoveHandler(KeyDownEvent, OnFloatingWindowKeyDown);
      host.RemoveHandler(KeyDownEvent, OnUnhandledKeyDown);
      host.RemoveHandler(PointerPressedEvent, OnAnyPointerPressed);
      host.RemoveHandler(PointerReleasedEvent, OnAnyPointerReleased);
      host.Closed -= OnFloatingWindowClosed;
    }
  }

  // Handled events too: a button takes its own press and release.
  private void TrackPointer(Window window)
  {
    window.AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    window.AddHandler(PointerReleasedEvent, OnAnyPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
  }

  private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
  {
    _pointerPressed = true;
  }

  // After the release has reached the clicked control (bubble), the waiting focus move runs.
  private void OnAnyPointerReleased(object? sender, PointerReleasedEventArgs e)
  {
    _pointerPressed = false;
    if (_focusAfterRelease is { } focus)
    {
      _focusAfterRelease = null;
      Dispatcher.UIThread.Post(focus, DispatcherPriority.Input);
    }
  }

  // Floating windows follow this window's theme.
  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);
    if (change.Property == RequestedThemeVariantProperty && _factory is not null)
    {
      foreach (HostWindow host in _factory.HostWindows.OfType<HostWindow>())
      {
        host.RequestedThemeVariant = RequestedThemeVariant;
      }
    }
  }

  // A click on a button in another pane (or on an inactive tab's ×) activates that tab while the
  // button is pressed; taking the focus away from the button then would cancel its click (UI-19). So
  // while a mouse button is held the focus waits for its release, and a view that has the focus by
  // then keeps it where it is.
  private void FocusWhenShown(Control view, Action focus)
  {
    void FocusUnlessWithin()
    {
      if (!view.IsKeyboardFocusWithin)
      {
        focus();
      }
    }

    void FocusNowOrAfterRelease()
    {
      if (_pointerPressed)
      {
        _focusAfterRelease = FocusUnlessWithin;
      }
      else
      {
        FocusUnlessWithin();
      }
    }

    if (TopLevel.GetTopLevel(view) is not null)
    {
      Dispatcher.UIThread.Post(FocusNowOrAfterRelease, DispatcherPriority.Input);
      return;
    }

    void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
      view.AttachedToVisualTree -= OnAttached;
      Dispatcher.UIThread.Post(FocusNowOrAfterRelease, DispatcherPriority.Input);
    }

    view.AttachedToVisualTree += OnAttached;
  }
}