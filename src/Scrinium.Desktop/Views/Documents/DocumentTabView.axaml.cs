using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Scrinium.Client.Inspecting;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// One open document's view (DOCK-1): toolbar, page strip and page. Its data context is the
/// document's <see cref="DocumentViewModel"/>. It is created once per open document and lives until
/// the tab closes (<see cref="ReleaseAsync"/>). The code-behind only turns the viewer keys (in the
/// panel and in the web page, see <see cref="ViewerKeys"/>) and Ctrl+wheel into the document's
/// commands, sends Escape back to the search tab, handles Enter in the page box (shaking it when the
/// page doesn't exist) and the find box's keys, tells the document which strip entries are on screen
/// and what the page viewer reported, and keeps the current thumbnail in view. In a narrow pane (side
/// by side, UI-19) it switches the toolbar to its compact form and opens and closes its find row. It keeps Pages and
/// Details in the layout while they are pinned and otherwise in popups over the page (UI-38). T and Y open Details with its
/// tag, type, status or assignee picker, and the app's own keys pressed in the web page are passed to the window (UI-31).
/// </summary>
public sealed partial class DocumentTabView : UserControl
{
  private readonly DocumentViewModel? _document;
  private readonly DocumentWorkspaceViewModel? _workspace;

  // The compact toolbar's find row was opened (its button or Ctrl+F) and not closed since.
  private bool _findRowOpen;

  // Presses elsewhere while Pages or Details is a flyout, and which panel was one when last looked at (UI-38).
  private OutsidePressWatcher? _pagesOutsidePress;
  private OutsidePressWatcher? _detailsOutsidePress;
  private PanelsShown _shown;

  // Which panels are shown, and how.
  private readonly record struct PanelsShown(bool PagesFlyout, bool PagesDocked, bool DetailsFlyout, bool DetailsDocked);

  /// <summary>Creates an empty view (XAML previewer only).</summary>
  public DocumentTabView()
  {
    InitializeComponent();
    ViewerPanel.KeyDown += OnViewerKeyDown;
    PageView.PageKeyPressed += OnPageKeyPressed;
    PageView.PageInfoReported += OnPageInfoReported;
    PageView.PagePressed += OnPagePressed;
    PageArea.SizeChanged += (_, _) => UpdateFlyoutSizes();

    // Also from the pickers opened from Details: the event goes on from a popup to the control that opened it.
    Inspector.AddHandler(GotFocusEvent, OnInspectorGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    PageArea.PointerWheelChanged += OnPageWheel;
    ThumbnailList.ContainerPrepared += OnThumbnailPrepared;
    ThumbnailList.ContainerClearing += OnThumbnailClearing;

    // Tunnel: the text boxes would otherwise take Enter and the arrows for themselves.
    PageBox.AddHandler(KeyDownEvent, OnPageBoxKeyDown, RoutingStrategies.Tunnel);
    PageBox.LostFocus += OnPageBoxLostFocus;
    FindInDocumentBox.AddHandler(KeyDownEvent, OnFindBoxKeyDown, RoutingStrategies.Tunnel);
    FindRowButton.IsCheckedChanged += OnFindRowButtonChanged;
    AddZoomChoices();
  }

  /// <summary>Below this width the toolbar is compact (UI-19): two documents side by side rarely have more.</summary>
  public const double CompactToolbarWidth = 900;

  /// <summary>Returns whether a document view of this width gets the compact toolbar (UI-19).</summary>
  /// <param name="width">The view's width; 0 before it is laid out.</param>
  public static bool IsCompactWidth(double width) => width > 0 && width < CompactToolbarWidth;

  /// <summary><c>true</c> while the toolbar is compact (UI-19).</summary>
  public bool IsCompact => ViewerToolbar.Classes.Contains("compact");

  /// <summary>Below this width the compact toolbar is tight too: the zoom box moves into the More menu (UI-19).</summary>
  public const double TightToolbarWidth = 440;

  /// <summary>Returns whether a document view of this width gets the tight toolbar (UI-19).</summary>
  /// <param name="width">The view's width; 0 before it is laid out.</param>
  public static bool IsTightWidth(double width) => width > 0 && width < TightToolbarWidth;

  /// <summary><c>true</c> while the toolbar is tight (UI-19).</summary>
  public bool IsTight => ViewerToolbar.Classes.Contains("tight");

  /// <param name="document">The open document.</param>
  /// <param name="workspace">The open documents, for Escape (back to the search tab).</param>
  /// <param name="webViewFactory">Creates the page's web view (<see cref="PdfPageView.WebViewFactory"/>).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTabView(DocumentViewModel document, DocumentWorkspaceViewModel workspace, Func<NativeWebView?> webViewFactory)
    : this()
  {
    ArgumentNullException.ThrowIfNull(document);
    ArgumentNullException.ThrowIfNull(workspace);
    ArgumentNullException.ThrowIfNull(webViewFactory);
    _document = document;
    _workspace = workspace;
    PageView.WebViewFactory = webViewFactory;
    DataContext = document;
    document.PropertyChanged += OnDocumentPropertyChanged;

    // Set here and not inherited, so moving a panel between its places doesn't empty it.
    PageStrip.DataContext = document;
    Inspector.DataContext = document.Inspector;
    Inspector.DetailsPinButton.Panel = document.DetailsPanel;
    document.PagesPanel.PropertyChanged += OnPanelChanged;
    document.DetailsPanel.PropertyChanged += OnPanelChanged;
    _pagesOutsidePress = new OutsidePressWatcher(PageStrip, document.PagesPanel, document.DismissFlyouts);
    _detailsOutsidePress = new OutsidePressWatcher(Inspector, document.DetailsPanel, document.DismissFlyouts);
    UpdatePanels();
  }

  /// <summary>The page strip's width.</summary>
  public const double StripWidth = 132;

  // The clear strip at a flyout's inner edge that its shadow is drawn in; as the XAML's padding.
  private const double ShadowWidth = 16;

  // The focus rules (UI-38): opening Details as a flyout moves the focus into it; Pages never takes the focus, so the page
  // keys keep working. A toggle closing a flyout moves the focus to the page. Pinning leaves the focus on the pin.
  private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (_document is null)
    {
      return;
    }

    PanelsShown before = _shown;
    bool detailsHadFocus = Inspector.IsKeyboardFocusWithin;
    UpdatePanels();
    if (_shown == before)
    {
      return;
    }

    if (_shown.PagesFlyout && !before.PagesFlyout)
    {
      ShowCurrentThumbnail();
    }

    if (_shown.DetailsFlyout && !before.DetailsFlyout && !before.DetailsDocked)
    {
      Dispatcher.UIThread.Post(() => Inspector.Focus(), DispatcherPriority.Input);
    }
    else if (detailsHadFocus && ((_shown.DetailsFlyout && before.DetailsDocked) || (_shown.DetailsDocked && before.DetailsFlyout)))
    {
      Dispatcher.UIThread.Post(() => Inspector.DetailsPinButton.Focus(), DispatcherPriority.Input);
    }

    bool closed = (before.PagesFlyout && !_document.PagesPanel.IsOpen) || (before.DetailsFlyout && !_document.DetailsPanel.IsOpen);
    if (closed)
    {
      // Looked at when it runs, not now: a closing popup gives the focus back to its toggle for a moment, also when the
      // press that closed it is on another button, and taking the focus from that button would cancel its click.
      SidePanelState panel = before.PagesFlyout ? _document.PagesPanel : _document.DetailsPanel;
      Dispatcher.UIThread.Post(() => FocusViewerFromToggle(panel), DispatcherPriority.Input);
    }
  }

  private void FocusViewerFromToggle(SidePanelState panel)
  {
    if (SidePanel.IsToggleFocused(this, panel))
    {
      FocusViewer();
    }
  }

  // Puts each panel where it belongs and shows it. A popup closes before its panel leaves it, and opens after.
  private void UpdatePanels()
  {
    if (_document is not { } document)
    {
      return;
    }

    SidePanelState pages = document.PagesPanel;
    SidePanelState details = document.DetailsPanel;
    PagesFlyout.IsOpen &= pages.IsFlyout;
    DetailsFlyout.IsOpen &= details.IsFlyout;
    Place(PageStrip, pages, PagesDock, PagesFlyoutHost);
    Place(Inspector, details, DetailsDock, DetailsFlyoutHost);
    UpdateInspectorColumn();
    UpdateFlyoutSizes();
    PagesFlyout.IsOpen = pages.IsFlyout;
    DetailsFlyout.IsOpen = details.IsFlyout;
    _pagesOutsidePress?.Update();
    _detailsOutsidePress?.Update();
    _shown = new PanelsShown(pages.IsFlyout, pages.IsDocked, details.IsFlyout, details.IsDocked);
  }

  private static void Place(Control panel, SidePanelState state, Decorator dock, Decorator flyout)
  {
    (Decorator to, Decorator from) = state.DocksWhenOpen ? (dock, flyout) : (flyout, dock);
    if (!ReferenceEquals(to.Child, panel))
    {
      from.Child = null;
      to.Child = panel;
    }

    panel.IsVisible = state.IsOpen;
  }

  // A flyout is as tall as the page area; Details has the width the splitter last gave it.
  private void UpdateFlyoutSizes()
  {
    Size area = PageArea.Bounds.Size;
    PagesFlyoutArea.Height = area.Height;
    PagesFlyoutArea.Width = SidePanel.FlyoutWidth(StripWidth, area.Width) + ShadowWidth;
    DetailsFlyoutArea.Height = area.Height;
    DetailsFlyoutArea.Width = SidePanel.FlyoutWidth(_inspectorWidth, area.Width) + ShadowWidth;
  }

  // An open popup must not outlive its view: the tab was switched, split or floated.
  protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnDetachedFromVisualTree(e);
    _document?.CloseFlyouts();
  }

  private void OnInspectorGotFocus(object? sender, RoutedEventArgs e)
  {
    if (e.Source is Control focused)
    {
      NativeKeyboard.TakeFromPage(focused);
    }
  }

  private void OnPagePressed(object? sender, EventArgs e) => _workspace?.ReportPagePressed();

  /// <summary>The inspector's width when it opens (UI-14); the splitter changes it between <see cref="InspectorMinWidth"/> and <see cref="InspectorMaxWidth"/>.</summary>
  public const double InspectorWidth = 380;

  /// <summary>The narrowest the inspector can be dragged.</summary>
  public const double InspectorMinWidth = 280;

  /// <summary>The widest the inspector can be dragged.</summary>
  public const double InspectorMaxWidth = 720;

  /// <summary>The inspector beside the page (UI-14).</summary>
  public InspectorPanel InspectorView => Inspector;

  // The inspector's width as the user last left it with the splitter.
  private double _inspectorWidth = InspectorWidth;

  // Opens or closes the inspector's column, keeping the width the splitter gave it.
  private void UpdateInspectorColumn()
  {
    ColumnDefinition column = PageAndInspector.ColumnDefinitions[2];
    if (column.Width.IsAbsolute && column.Width.Value > 0)
    {
      _inspectorWidth = column.Width.Value;
    }

    bool open = _document?.DetailsPanel.IsDocked == true;
    column.MinWidth = open ? InspectorMinWidth : 0;
    column.MaxWidth = open ? InspectorMaxWidth : double.PositiveInfinity;
    column.Width = new GridLength(open ? _inspectorWidth : 0);
  }

  /// <summary>The document this view shows, or <c>null</c> for the previewer's empty view.</summary>
  public DocumentViewModel? Document => _document;

  /// <summary>The page area (for the docking check's diagnostics).</summary>
  public PdfPageView Page => PageView;

  /// <summary>Gives the keyboard focus to the document, so its keys flip pages.</summary>
  public void FocusViewer()
  {
    ViewerPanel.Focus();
  }

  /// <summary>Puts the keyboard focus in the find box with its text selected (Ctrl+F); a compact toolbar opens its find row first.</summary>
  public void FocusFind()
  {
    if (IsCompact && !_findRowOpen)
    {
      _findRowOpen = true;
      UpdateFindRow();

      // The row is laid out before its box can take the focus.
      Dispatcher.UIThread.Post(FocusFindBox, DispatcherPriority.Input);
      return;
    }

    FocusFindBox();
  }

  private void FocusFindBox()
  {
    FindInDocumentBox.Focus();
    FindInDocumentBox.SelectAll();
  }

  protected override void OnSizeChanged(SizeChangedEventArgs e)
  {
    base.OnSizeChanged(e);
    ViewerToolbar.Classes.Set("compact", IsCompactWidth(e.NewSize.Width));
    bool tight = IsTightWidth(e.NewSize.Width);
    ViewerToolbar.Classes.Set("tight", tight);
    MoreZoomItem.IsVisible = tight;
    UpdateFindRow();
  }

  // The More menu's Zoom entries, one per zoom choice; the shown one is checked when the menu opens.
  private void AddZoomChoices()
  {
    foreach (ZoomOption option in ZoomOption.All)
    {
      MenuItem item = new() { Header = option.Label, ToggleType = MenuItemToggleType.Radio, GroupName = "Zoom", Tag = option };
      item.Click += (_, _) =>
      {
        if (_document is not null)
        {
          _document.Zoom = option;
        }
      };
      MoreZoomItem.Items.Add(item);
    }

    MoreZoomItem.SubmenuOpened += (_, _) =>
    {
      foreach (MenuItem item in MoreZoomItem.Items.OfType<MenuItem>())
      {
        item.IsChecked = Equals(item.Tag, _document?.Zoom);
      }
    };
  }

  // The compact toolbar's find row shows while it was opened, or while there is something to find.
  private void UpdateFindRow()
  {
    bool open = IsCompact && (_findRowOpen || !string.IsNullOrWhiteSpace(_document?.FindText));
    ViewerToolbar.Classes.Set("findOpen", open);
    FindRowButton.IsChecked = open;
  }

  private void OnFindRowButtonChanged(object? sender, RoutedEventArgs e)
  {
    bool open = FindRowButton.IsChecked == true;
    if (open == ViewerToolbar.Classes.Contains("findOpen"))
    {
      return;
    }

    if (open)
    {
      FocusFind();
      return;
    }

    // Closing the row leaves what was found; the text stays for the next time.
    _findRowOpen = false;
    if (_document is not null)
    {
      _document.FindText = string.Empty;
    }

    UpdateFindRow();
    FocusViewer();
  }

  /// <summary>The tab was closed: stops following the document and frees the page's web view.</summary>
  public Task ReleaseAsync()
  {
    if (_document is not null)
    {
      _document.PropertyChanged -= OnDocumentPropertyChanged;
      _document.PagesPanel.PropertyChanged -= OnPanelChanged;
      _document.DetailsPanel.PropertyChanged -= OnPanelChanged;
    }

    _pagesOutsidePress?.Stop();
    _detailsOutsidePress?.Stop();
    PageView.PagePressed -= OnPagePressed;

    PageView.PageInfoReported -= OnPageInfoReported;

    return PageView.ReleaseAsync();
  }

  private void OnViewerKeyDown(object? sender, KeyEventArgs e)
  {
    ViewerKeyAction action = ViewerKeys.FromKey(e.Key, e.KeyModifiers);

    // In a text box the arrows, Home, End and letters edit the text; Escape leaves the box.
    if (e.Source is TextBox && ViewerKeys.IsTyping(action))
    {
      return;
    }

    // UI-38: Escape closes a picker opened from Details first, then the flyout, also from a text box in it. The page box
    // and the find box keep their own Escape.
    if (action == ViewerKeyAction.BackToSearch
      && !ReferenceEquals(e.Source, PageBox)
      && !ReferenceEquals(e.Source, FindInDocumentBox)
      && (CloseDetailsPicker() || CloseFlyouts()))
    {
      e.Handled = true;
      return;
    }

    if (e.Source is TextBox && action == ViewerKeyAction.BackToSearch)
    {
      // Escape in an empty find box also closes the compact toolbar's find row.
      if (ReferenceEquals(e.Source, FindInDocumentBox) && string.IsNullOrWhiteSpace(_document?.FindText))
      {
        _findRowOpen = false;
        UpdateFindRow();
      }

      FocusViewer();
      e.Handled = true;
      return;
    }

    if (Run(action))
    {
      e.Handled = true;
    }
  }

  private async void OnPageBoxKeyDown(object? sender, KeyEventArgs e)
  {
    // async void: an event handler.
    if (e.Key != Key.Enter || _document is null)
    {
      return;
    }

    e.Handled = true;
    if (await _document.GoToPageBoxAsync())
    {
      FocusViewer();
    }
    else
    {
      await ShakePageBoxAsync();
    }
  }

  private void OnPageBoxLostFocus(object? sender, RoutedEventArgs e)
  {
    _document?.ResetPageBox();
  }

  private void OnFindBoxKeyDown(object? sender, KeyEventArgs e)
  {
    if (_document is null)
    {
      return;
    }

    ICommand? command = (e.Key, e.KeyModifiers) switch
    {
      (Key.Enter, KeyModifiers.None) => _document.SubmitFindCommand,
      (Key.Enter, KeyModifiers.Shift) or (Key.Up, KeyModifiers.None) => _document.FindPreviousCommand,
      (Key.Down, KeyModifiers.None) => _document.FindNextCommand,
      _ => null,
    };
    if (command is null)
    {
      return;
    }

    e.Handled = true;
    if (command.CanExecute(null))
    {
      command.Execute(null);
    }
  }

  // A page number that doesn't exist shakes the box (its number is already back). The margins move
  // it sideways without changing its width, so nothing beside it moves.
  private Task ShakePageBoxAsync()
  {
    static KeyFrame Frame(double cue, double offset) =>
      new() { Cue = new Cue(cue), Setters = { new Setter(MarginProperty, new Thickness(offset, 0, -offset, 0)) } };

    Animation shake = new()
    {
      Duration = TimeSpan.FromMilliseconds(300),
      Children = { Frame(0, 0), Frame(0.2, -6), Frame(0.4, 6), Frame(0.6, -4), Frame(0.8, 4), Frame(1, 0) },
    };
    return shake.RunAsync(PageBox);
  }

  // Ctrl+wheel over the page area zooms (over the web page itself, viewer.js sends it as a key).
  private void OnPageWheel(object? sender, PointerWheelEventArgs e)
  {
    if (e.KeyModifiers == KeyModifiers.Control && e.Delta.Y != 0
      && Run(e.Delta.Y > 0 ? ViewerKeyAction.ZoomIn : ViewerKeyAction.ZoomOut))
    {
      e.Handled = true;
    }
  }

  private void OnPageInfoReported(object? sender, PageInfoEventArgs e)
  {
    _document?.ReportPage(e.Info);
  }

  // The virtualizing strip prepares a container for each entry it shows and clears it when the entry
  // scrolls away: only those entries' thumbnails are fetched.
  private void OnThumbnailPrepared(object? sender, ContainerPreparedEventArgs e)
  {
    if (_document is not null && e.Index < _document.Thumbnails.Count)
    {
      _document.ShowThumbnail(_document.Thumbnails[e.Index]);
    }
  }

  private void OnThumbnailClearing(object? sender, ContainerClearingEventArgs e)
  {
    if (_document is not null && e.Container.DataContext is ThumbnailItem item)
    {
      _document.HideThumbnail(item);
    }
  }

  private void OnPageKeyPressed(object? sender, PageKeyEventArgs e)
  {
    if (ShellKeys.FromBrowserKey(e.Key) is not { } gesture)
    {
      Run(ViewerKeys.FromBrowserKey(e.Key));
      return;
    }

    // One of the app's keys (UI-31): the window handles it as if it was pressed here. The page gives up Windows' keyboard
    // focus first, or typing would go on in the page.
    ViewerPanel.Focus();
    NativeKeyboard.TakeFromPage(ViewerPanel);
    ViewerPanel.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Source = ViewerPanel, Key = gesture.Key, KeyModifiers = gesture.KeyModifiers });
  }

  // T, Y and S (UI-31, WORK-1): Details at its Details tab, then the picker, whose button must be laid out before the picker opens at it.
  private void OpenDetailsPicker(ICommand open)
  {
    if (_document is not { } document)
    {
      return;
    }

    document.Inspector.SelectTabCommand.Execute(InspectorTab.Details);
    document.DetailsPanel.IsOpen = true;
    Dispatcher.UIThread.Post(() => open.Execute(null), DispatcherPriority.Input);
  }

  /// <summary>Puts the keyboard focus in the page box with its number selected (Ctrl+G, UI-31).</summary>
  public void FocusPageBox()
  {
    PageBox.Focus();
    PageBox.SelectAll();
    NativeKeyboard.TakeFromPage(PageBox);
  }

  // A picker opened from Details: Escape only closes the picker.
  private bool CloseDetailsPicker()
  {
    if (_document is not { DetailsPanel.IsOpen: true, Inspector.Properties: { } properties } || !(properties.IsTypePickerOpen || properties.IsTagPickerOpen || properties.IsStatusPickerOpen || properties.IsAssigneePickerOpen))
    {
      return false;
    }

    properties.IsTypePickerOpen = false;
    properties.IsTagPickerOpen = false;
    properties.IsStatusPickerOpen = false;
    properties.IsAssigneePickerOpen = false;
    if (_document.DetailsPanel.IsFlyout)
    {
      Inspector.Focus();
    }
    else
    {
      FocusViewer();
    }

    return true;
  }

  /// <summary>Closes the document's flyout, if one is open, and moves the focus to the page (Escape, UI-38).</summary>
  /// <returns><c>true</c> when a flyout was closed.</returns>
  public bool CloseFlyouts()
  {
    if (_document?.CloseFlyouts() != true)
    {
      return false;
    }

    FocusViewer();
    return true;
  }

  // F7 (UI-31): closing Details by key gives the focus back to the page, so its keys go on working.
  private void ToggleDetails(DocumentViewModel document)
  {
    bool hadFocus = Inspector.IsKeyboardFocusWithin;
    document.DetailsPanel.Toggle();
    if (hadFocus && !document.DetailsPanel.IsOpen)
    {
      FocusViewer();
    }
  }

  private bool Run(ViewerKeyAction action)
  {
    if (_document is null || _workspace is null)
    {
      return false;
    }

    if (action == ViewerKeyAction.BackToSearch)
    {
      if (CloseFlyouts())
      {
        return true;
      }

      _workspace.ActivateSearch();
      return true;
    }

    if (action == ViewerKeyAction.FocusFind)
    {
      FocusFind();
      return true;
    }

    switch (action)
    {
      case ViewerKeyAction.FocusPageBox:
        FocusPageBox();
        return true;
      case ViewerKeyAction.TogglePages:
        _document.PagesPanel.Toggle();
        return true;
      case ViewerKeyAction.ToggleDetails:
        ToggleDetails(_document);
        return true;
      case ViewerKeyAction.Tag:
        OpenDetailsPicker(_document.Inspector.Properties.OpenTagPickerForSeveralCommand);
        return true;
      case ViewerKeyAction.SetType:
        OpenDetailsPicker(_document.Inspector.Properties.OpenTypePickerCommand);
        return true;
      case ViewerKeyAction.SetStatus:
        OpenDetailsPicker(_document.Inspector.Properties.OpenStatusPickerCommand);
        return true;
    }

    ICommand? command = action switch
    {
      ViewerKeyAction.Previous => _document.PreviousCommand,
      ViewerKeyAction.Next => _document.NextCommand,
      ViewerKeyAction.First => _document.FirstCommand,
      ViewerKeyAction.Last => _document.LastCommand,
      ViewerKeyAction.FindNext => _document.FindNextCommand,
      ViewerKeyAction.FindPrevious => _document.FindPreviousCommand,
      ViewerKeyAction.ZoomIn => _document.ZoomInCommand,
      ViewerKeyAction.ZoomOut => _document.ZoomOutCommand,
      ViewerKeyAction.ResetZoom => _document.ResetZoomCommand,
      ViewerKeyAction.Rotate => _document.RotateCommand,
      _ => null,
    };
    if (command is null)
    {
      return false;
    }

    if (command.CanExecute(null))
    {
      command.Execute(null);
    }

    return true;
  }

  // Keeps the current page's thumbnail visible when the page changes by buttons or keys, and the
  // compact find row open while there is something to find.
  private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentViewModel.FindText))
    {
      UpdateFindRow();
      return;
    }

    if (e.PropertyName == nameof(DocumentViewModel.CurrentIndex))
    {
      ShowCurrentThumbnail();
    }
  }

  private void ShowCurrentThumbnail()
  {
    if (_document is null || _document.CurrentIndex >= _document.Thumbnails.Count)
    {
      return;
    }

    int index = _document.CurrentIndex;
    Dispatcher.UIThread.Post(
      () =>
      {
        if (index < ThumbnailList.ItemCount)
        {
          ThumbnailList.ScrollIntoView(index);
        }
      },
      DispatcherPriority.Background);
  }
}