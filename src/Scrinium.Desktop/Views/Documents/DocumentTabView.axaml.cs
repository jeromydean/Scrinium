using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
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
/// by side, UI-19) it switches the toolbar to its compact form and opens and closes its find row.
/// </summary>
public sealed partial class DocumentTabView : UserControl
{
  private readonly DocumentViewModel? _document;
  private readonly DocumentWorkspaceViewModel? _workspace;

  // The compact toolbar's find row was opened (its button or Ctrl+F) and not closed since.
  private bool _findRowOpen;

  /// <summary>Creates an empty view (XAML previewer only).</summary>
  public DocumentTabView()
  {
    InitializeComponent();
    ViewerPanel.KeyDown += OnViewerKeyDown;
    PageView.PageKeyPressed += OnPageKeyPressed;
    PageView.PageInfoReported += OnPageInfoReported;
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
    UpdateInspectorColumn();
  }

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

    bool open = _document?.IsInspectorOpen == true;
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
    }

    PageView.PageInfoReported -= OnPageInfoReported;

    return PageView.ReleaseAsync();
  }

  private void OnViewerKeyDown(object? sender, KeyEventArgs e)
  {
    ViewerKeyAction action = ViewerKeys.FromKey(e.Key, e.KeyModifiers);

    // In the page box and the find box, the arrows, Home and End edit the text; Escape leaves the box.
    if (e.Source is TextBox && action is ViewerKeyAction.Previous or ViewerKeyAction.Next or ViewerKeyAction.First or ViewerKeyAction.Last)
    {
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
    Run(ViewerKeys.FromBrowserKey(e.Key));
  }

  private bool Run(ViewerKeyAction action)
  {
    if (_document is null || _workspace is null)
    {
      return false;
    }

    if (action == ViewerKeyAction.BackToSearch)
    {
      _workspace.ActivateSearch();
      return true;
    }

    if (action == ViewerKeyAction.FocusFind)
    {
      FocusFind();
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

    if (e.PropertyName == nameof(DocumentViewModel.IsInspectorOpen))
    {
      UpdateInspectorColumn();
      return;
    }

    if (e.PropertyName != nameof(DocumentViewModel.CurrentIndex)
      || _document is null
      || _document.CurrentIndex >= _document.Thumbnails.Count)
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