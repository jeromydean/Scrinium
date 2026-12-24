using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search area (UI-17): the filter panel, the results header and rows, the preview pane and the
/// empty states. Its data context is a <see cref="MainWindowViewModel"/>. The code-behind only loads
/// the next page near the end of the list, tells the view model which rows are on screen (their
/// thumbnails load only then, UI-10), opens the selected result on a double-click or Enter (beside
/// the open documents on Ctrl+Enter or a middle click, UI-19), and closes the preview on Escape. In a
/// narrow pane, or while a document is beside it, it hides the preview and moves the filter panel over
/// the results (UI-19). A click on a row's check box or Space ticks the row (UI-26), Shift for a range.
/// UI-30: the list, the table and the grid are three ListBoxes over the same results, with the same handlers; the
/// keys and opening act on the visible one, and a view change moves the focus and the scroll to the selected result.
/// </summary>
public sealed partial class SearchView : UserControl
{
  public SearchView()
  {
    InitializeComponent();
    foreach (ListBox list in ResultLists)
    {
      list.AddHandler(ScrollViewer.ScrollChangedEvent, OnResultsScrolled);
      list.DoubleTapped += OnResultDoubleTapped;
      list.AddHandler(PointerPressedEvent, OnResultPointerPressed, RoutingStrategies.Tunnel);
      list.ContainerPrepared += OnResultContainerPrepared;
      list.ContainerClearing += OnResultContainerClearing;

      // Tunnel: the list would otherwise take Enter for itself.
      list.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
    }
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  // The search, watched for the result view changing (UI-30).
  private SearchViewModel? _search;

  /// <summary>The list, the table and the grid (UI-30).</summary>
  private IEnumerable<ListBox> ResultLists => [ResultsList, ResultsTable, ResultsGrid];

  /// <summary>The visible results: the list, the table or the grid (UI-30).</summary>
  public ListBox ActiveResultsList => ViewModel?.Search.ResultView switch
  {
    ResultView.Table => ResultsTable,
    ResultView.Grid => ResultsGrid,
    _ => ResultsList,
  };

  // Whether the filter panel was open when the search became narrow, to open it again when it widens.
  private bool _filtersOpenBeforeNarrow;

  // The open documents, watched for a beside pane.
  private DocumentWorkspaceViewModel? _workspace;

  // The filters, watched for the panel opening and closing (UI-27).
  private SearchFiltersViewModel? _filters;

  // The search area is about 1024 px wide in a window at its 1100 px minimum (wide).
  /// <summary>Below this width the search is narrow (UI-19): no preview, and the filter panel opens over the results.</summary>
  public const double NarrowWidth = 640;

  /// <summary>The filter panel's width when it is in the layout.</summary>
  public const double FilterPanelWidth = 260;

  /// <summary>The preview's width.</summary>
  public const double PreviewWidth = 400;

  /// <summary>The narrowest the results column may get before the preview gives way (UI-27).</summary>
  public const double MinResultsWidth = 480;

  /// <summary>
  /// Returns whether the preview would leave the results column narrower than <see cref="MinResultsWidth"/> in a
  /// search area of this width (UI-27): then the preview stays closed until the filter panel closes or the
  /// window widens. At the window's 1100 px minimum that is so while the filter panel is open.
  /// </summary>
  /// <param name="width">The area's width; 0 before it is laid out.</param>
  /// <param name="filtersOpen">Whether the filter panel is open in the layout.</param>
  public static bool IsPreviewCrowded(double width, bool filtersOpen) =>
    width > 0 && width - (filtersOpen ? FilterPanelWidth : 0) - PreviewWidth < MinResultsWidth;

  /// <summary>Returns whether a search area of this width is narrow (UI-19).</summary>
  /// <param name="width">The area's width; 0 before it is laid out.</param>
  public static bool IsNarrowWidth(double width) => width > 0 && width < NarrowWidth;

  /// <summary>
  /// Returns whether the search takes its narrow layout (UI-19): while a document is beside it (that pane shows the
  /// selected result, so the preview gives way), or when it is narrow.
  /// </summary>
  /// <param name="width">The area's width; 0 before it is laid out.</param>
  /// <param name="hasBesidePane">Whether the main window has a beside pane.</param>
  public static bool IsNarrowLayout(double width, bool hasBesidePane) => width > 0 && (hasBesidePane || IsNarrowWidth(width));

  /// <summary><c>true</c> while the search is narrow (UI-19).</summary>
  public bool IsNarrow => Classes.Contains("narrow");

  protected override void OnSizeChanged(SizeChangedEventArgs e)
  {
    base.OnSizeChanged(e);
    UpdateNarrow();
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    if (_workspace is not null)
    {
      _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
    }

    _workspace = ViewModel?.Documents;
    if (_workspace is not null)
    {
      _workspace.PropertyChanged += OnWorkspacePropertyChanged;
    }

    if (_filters is not null)
    {
      _filters.PropertyChanged -= OnFiltersPropertyChanged;
    }

    _filters = ViewModel?.Search.Filters;
    if (_filters is not null)
    {
      _filters.PropertyChanged += OnFiltersPropertyChanged;
    }

    if (_search is not null)
    {
      _search.PropertyChanged -= OnSearchPropertyChanged;
    }

    _search = ViewModel?.Search;
    if (_search is not null)
    {
      _search.PropertyChanged += OnSearchPropertyChanged;
    }

    UpdateNarrow();
  }

  // UI-30: the new view shows the selected result, and takes the focus when the old view had it.
  private void OnSearchPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(SearchViewModel.ResultView))
    {
      return;
    }

    bool hadFocus = ResultLists.Any(l => l.IsKeyboardFocusWithin);
    Dispatcher.UIThread.Post(() =>
    {
      ListBox list = ActiveResultsList;
      if (list.SelectedIndex >= 0)
      {
        list.ScrollIntoView(list.SelectedIndex);
      }

      if (hadFocus)
      {
        FocusResults();
      }
    }, DispatcherPriority.Loaded);
  }

  private void OnFiltersPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SearchFiltersViewModel.IsOpen))
    {
      UpdateCrowded();
    }
  }

  // UI-27: the preview gives way while it would squeeze the results; narrow, it is hidden anyway.
  private void UpdateCrowded()
  {
    if (ViewModel is { } viewModel)
    {
      viewModel.IsPreviewCrowded = !IsNarrow && IsPreviewCrowded(Bounds.Width, viewModel.Search.Filters.IsOpen);
    }
  }

  private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentWorkspaceViewModel.HasBesidePane))
    {
      UpdateNarrow();
    }
  }

  private void UpdateNarrow()
  {
    SetNarrow(IsNarrowLayout(Bounds.Width, _workspace?.HasBesidePane == true));
    UpdateCrowded();
  }

  // Narrow: the preview stays closed (a document beside the search shows the selected result), and
  // the filter panel leaves the layout for an overlay that starts closed. Wide again, both come back.
  private void SetNarrow(bool narrow)
  {
    if (narrow == IsNarrow)
    {
      return;
    }

    Classes.Set("narrow", narrow);
    PreviewArea.IsVisible = !narrow;
    if (narrow)
    {
      SearchLayout.Children.Remove(FilterPanelArea);
      NarrowFilterHost.Child = FilterPanelArea;
      NarrowFilterHost.IsVisible = true;
    }
    else
    {
      NarrowFilterHost.Child = null;
      NarrowFilterHost.IsVisible = false;
      SearchLayout.Children.Insert(0, FilterPanelArea);
    }

    if (ViewModel is { } viewModel)
    {
      viewModel.IsSearchNarrow = narrow;
      if (narrow)
      {
        _filtersOpenBeforeNarrow = viewModel.Search.Filters.IsOpen;
        viewModel.Search.Filters.IsOpen = false;
      }
      else if (_filtersOpenBeforeNarrow)
      {
        viewModel.Search.Filters.IsOpen = true;
      }
    }
  }

  /// <summary>Creates the preview's web view (see <see cref="Viewer.PdfPageView.WebViewFactory"/>).</summary>
  public Func<NativeWebView?> PreviewWebViewFactory
  {
    get => PreviewArea.PreviewPageView.WebViewFactory;
    set => PreviewArea.PreviewPageView.WebViewFactory = value;
  }

  /// <summary>Gives the keyboard focus to the selected result in the visible view (the first when none is selected).</summary>
  public void FocusResults()
  {
    // The list's rows take the focus, not the list itself.
    ListBox list = ActiveResultsList;
    int row = Math.Max(list.SelectedIndex, 0);
    if (list.ContainerFromIndex(row) is null && list.ItemCount > row)
    {
      list.ScrollIntoView(row);
    }

    (list.ContainerFromIndex(row) ?? (Control)list).Focus();
  }

  private void OnResultsScrolled(object? sender, ScrollChangedEventArgs e)
  {
    if (e.Source is ScrollViewer scroll
      && ViewModel is { } viewModel
      && MainWindow.IsNearEnd(scroll.Offset.Y, scroll.Viewport.Height, scroll.Extent.Height))
    {
      viewModel.Search.LoadMoreCommand.Execute(null);
    }
  }

  // The virtualizing list prepares a container for each row it shows and clears it when the row
  // scrolls away (or the list is emptied).
  private void OnResultContainerPrepared(object? sender, ContainerPreparedEventArgs e)
  {
    // ItemFromContainer isn't set yet while the container is being prepared; the index is.
    if (sender is ListBox list
      && list.Items.Count > e.Index
      && list.Items[e.Index] is SearchResultItem item
      && ViewModel is { } viewModel)
    {
      viewModel.Search.ShowThumbnail(item);
    }
  }

  private void OnResultContainerClearing(object? sender, ContainerClearingEventArgs e)
  {
    if (e.Container.DataContext is SearchResultItem item && ViewModel is { } viewModel)
    {
      viewModel.Search.HideThumbnail(item);
    }
  }

  private void OnResultDoubleTapped(object? sender, TappedEventArgs e)
  {
    OpenSelectedResult();
  }

  // A middle click on a row opens it beside (UI-19), like Ctrl+Enter. A click on a row's check box ticks it
  // (UI-26), with Shift the range from the last ticked row, without selecting the row: the view model decides,
  // so a tick past the limit is refused and the box stays as it was.
  private void OnResultPointerPressed(object? sender, PointerPressedEventArgs e)
  {
    if (e.Source is not Visual source
      || source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not SearchResultItem item
      || ViewModel is not { } viewModel)
    {
      return;
    }

    PointerPointProperties pointer = e.GetCurrentPoint(sender as Visual).Properties;
    if (pointer.IsMiddleButtonPressed)
    {
      viewModel.OpenResultBesideCommand.Execute(item);
      e.Handled = true;
    }
    else if (pointer.IsLeftButtonPressed && source.FindAncestorOfType<CheckBox>(includeSelf: true) is { Name: "ResultSelectBox" })
    {
      viewModel.Search.ToggleSelection(item, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
      e.Handled = true;
    }
  }

  // Cancel in bulk Tag's list: closes it without changing anything.
  private void OnBulkTagCancel(object? sender, RoutedEventArgs e)
  {
    if (ViewModel is { } viewModel)
    {
      viewModel.Search.Bulk.IsTagPopupOpen = false;
    }
  }

  private void OnResultsKeyDown(object? sender, KeyEventArgs e)
  {
    ListBox list = sender as ListBox ?? ActiveResultsList;
    if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control
      && list.SelectedItem is SearchResultItem selected && ViewModel is { } besideViewModel)
    {
      besideViewModel.OpenResultBesideCommand.Execute(selected);
      e.Handled = true;
    }
    else if (e.Key == Key.Enter && OpenSelectedResult())
    {
      e.Handled = true;
    }
    else if (e.Key == Key.Space && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift
      && list.SelectedItem is SearchResultItem focused && ViewModel is { } selectViewModel)
    {
      // UI-26: Space ticks the focused row (Shift+Space the range from the last ticked row).
      selectViewModel.Search.ToggleSelection(focused, e.KeyModifiers == KeyModifiers.Shift);
      e.Handled = true;
    }
    else if (e.Key == Key.Escape && ViewModel is { Search.Preview.IsOpen: true } viewModel)
    {
      viewModel.Search.ClosePreviewCommand.Execute(null);
      e.Handled = true;
    }
  }

  private bool OpenSelectedResult()
  {
    if (ActiveResultsList.SelectedItem is not SearchResultItem item || ViewModel is not { } viewModel)
    {
      return false;
    }

    viewModel.OpenResultCommand.Execute(item);
    return true;
  }
}