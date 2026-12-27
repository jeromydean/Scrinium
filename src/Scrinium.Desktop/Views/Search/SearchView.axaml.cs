using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
/// narrow pane, or while a document is beside it, it hides the preview (UI-19). The filters are an
/// overlay of the main window (UI-44). A click on a row's check box or Space ticks the row (UI-26), Shift for a range.
/// UI-30: the list, the table and the grid are three ListBoxes over the same results, with the same handlers; the
/// keys and opening act on the visible one, and a view change moves the focus and the scroll to the selected result.
/// UI-31: <see cref="ResultKeys"/> lists the keys. A picker opens at the focused row, or at the selection bar's button while
/// results are ticked, with the focus in its text box; when it closes, the focus is back on the row.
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

    WatchPicker(RowTagPopup, RowTagPicker.FocusFilter);
    WatchPicker(BulkTagPopup, BulkTagPicker.FocusFilter);
    WatchPicker(BulkTypePopup, () => PickerKeys.FocusWhenOpen(BulkTypeFilterBox));
    WatchPicker(BulkStatusPopup, () => PickerKeys.FocusWhenOpen(BulkStatusFilterBox));
    WatchPicker(BulkAssignPopup, BulkAssigneePicker.FocusFilter);
    WatchPicker(BulkDuePopup, () => PickerKeys.FocusWhenOpen(BulkDuePicker));
    WatchPicker(BulkAccessTagNoticePopup, focus: null);
    PickerKeys.Attach(BulkTypePicker);
    PickerKeys.Attach(BulkStatusPicker);
    CalendarKeys.KeepEscape(BulkDuePicker);
    UpdatePickerTargets();

    ResultsCard.SizeChanged += (_, e) => ResultsWidthClasses.Apply(ResultsCard, e.NewSize.Width);
    ResultsTableHeaderRow.SizeChanged += (_, _) => UpdateTableWidth();
    PreviewArea.PreviewPageView.PagePressed += (_, _) => ViewModel?.DismissFlyouts();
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

  // The open documents, watched for a beside pane.
  private DocumentWorkspaceViewModel? _workspace;

  // The search area is about 1024 px wide in a window at its 1100 px minimum (wide).
  /// <summary>Below this width the search is narrow (UI-19): no preview.</summary>
  public const double NarrowWidth = 640;

  /// <summary>The preview's width.</summary>
  public const double PreviewWidth = 400;

  /// <summary>The narrowest the results column may get before the preview gives way (UI-27).</summary>
  public const double MinResultsWidth = 480;

  /// <summary>
  /// Returns whether the preview would leave the results column narrower than <see cref="MinResultsWidth"/> in a
  /// search area of this width (UI-27): then the preview stays closed until the window widens.
  /// </summary>
  /// <param name="width">The area's width; 0 before it is laid out.</param>
  public static bool IsPreviewCrowded(double width) => width > 0 && width - PreviewWidth < MinResultsWidth;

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

    if (_search is not null)
    {
      _search.PropertyChanged -= OnSearchPropertyChanged;
    }

    _search = ViewModel?.Search;
    UpdateTableWidth();
    if (_search is not null)
    {
      _search.PropertyChanged += OnSearchPropertyChanged;
    }

    UpdateNarrow();
  }

  // UI-47: how much the table's columns share, the header without its space over the check boxes.
  private void UpdateTableWidth()
  {
    if (ResultsTableHeaderRow.Bounds.Width > 0)
    {
      ViewModel?.Search.TableColumns.SetAvailableWidth(ResultsTableHeaderRow.Bounds.Width - HeaderSelectCell.Width);
    }
  }

  // The row the open picker belongs to (UI-31).
  private Control? _pickerRow;

  // Focus: gives the picker's text box the focus. Closed, by a key or by choosing an entry, the focus goes back to the results.
  private void WatchPicker(Popup popup, Action? focus)
  {
    popup.Opened += (_, _) => focus?.Invoke();
    popup.Closed += (_, _) => Dispatcher.UIThread.Post(ReturnToResults, DispatcherPriority.Input);
    popup.AddHandler(KeyDownEvent, OnPickerKeyDown, RoutingStrategies.Bubble);
    if (popup.Child is { } content)
    {
      content.AddHandler(KeyDownEvent, OnPickerKeyDown, RoutingStrategies.Bubble);
    }
  }

  private void OnPickerKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key != Key.Escape || e.Handled || ViewModel is not { } viewModel)
    {
      return;
    }

    viewModel.Search.Tagging.Close();
    viewModel.Search.Bulk.IsTagPopupOpen = false;
    viewModel.Search.Bulk.IsTypePopupOpen = false;
    viewModel.Search.Bulk.IsStatusPopupOpen = false;
    viewModel.Search.Bulk.IsAssignPopupOpen = false;
    viewModel.Search.Bulk.IsDuePopupOpen = false;
    e.Handled = true;
  }

  // Only when the closed picker left the focus nowhere, or on the button it was placed at: a click elsewhere keeps it there.
  private void ReturnToResults()
  {
    if (RowTagPopup.IsOpen || BulkTagPopup.IsOpen || BulkTypePopup.IsOpen || BulkStatusPopup.IsOpen || BulkAssignPopup.IsOpen || BulkDuePopup.IsOpen || BulkAccessTagNoticePopup.IsOpen
      || TopLevel.GetTopLevel(this) is not { } topLevel)
    {
      return;
    }

    object? focused = topLevel.FocusManager?.GetFocusedElement();
    if (focused is null || ReferenceEquals(focused, topLevel) || PickerButtons.Any(b => ReferenceEquals(focused, b))
      || focused is Visual { IsEffectivelyVisible: false } || focused is Visual visual && TopLevel.GetTopLevel(visual) is null)
    {
      FocusResults();
    }
  }

  private IEnumerable<Button> PickerButtons => [BulkTagButton, BulkTypeButton, BulkStatusButton, BulkAssignButton, BulkDueButton];

  // Ticked results: at the selection bar's buttons; otherwise at the focused row.
  private void UpdatePickerTargets()
  {
    bool ticked = ViewModel?.Search.HasSelection == true;
    Control row = _pickerRow is { IsEffectivelyVisible: true } shown ? shown : ActiveResultsList;
    RowTagPopup.PlacementTarget = row;
    BulkTypePopup.PlacementTarget = ticked ? BulkTypeButton : row;
    BulkStatusPopup.PlacementTarget = ticked ? BulkStatusButton : row;
    BulkAccessTagNoticePopup.PlacementTarget = ticked ? BulkTagButton : row;
  }

  // UI-30: the new view shows the selected result, and takes the focus when the old view had it.
  private void OnSearchPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SearchViewModel.HasSelection))
    {
      UpdatePickerTargets();
      return;
    }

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

  // UI-27: the preview gives way while it would squeeze the results; narrow, it is hidden anyway.
  private void UpdateCrowded()
  {
    if (ViewModel is { } viewModel)
    {
      viewModel.IsPreviewCrowded = !IsNarrow && IsPreviewCrowded(Bounds.Width);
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

  // Narrow: the preview stays closed (a document beside the search shows the selected result). Wide again, it comes back.
  private void SetNarrow(bool narrow)
  {
    if (narrow == IsNarrow)
    {
      return;
    }

    Classes.Set("narrow", narrow);
    PreviewArea.IsVisible = !narrow;
    if (ViewModel is { } viewModel)
    {
      viewModel.IsSearchNarrow = narrow;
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

  /// <summary>As <see cref="FocusResults"/>, and selects the first result when none is selected, so the result keys have one (UI-31).</summary>
  public void SelectAndFocusResults()
  {
    ListBox list = ActiveResultsList;
    if (list.SelectedIndex < 0 && list.ItemCount > 0)
    {
      list.SelectedIndex = 0;
    }

    FocusResults();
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

  // Two quick clicks on a value filter by it; they don't open the row (UI-46).
  private void OnResultDoubleTapped(object? sender, TappedEventArgs e)
  {
    if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true)?.Classes.Contains("valueLink") != true)
    {
      OpenSelectedResult();
    }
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
    if (ViewModel is { } viewModel)
    {
      e.Handled = Run(ResultKeys.FromKey(e.Key, e.KeyModifiers), viewModel, list) || e.Handled;
    }
  }

  // Returns false for a key that is left to the list or the window.
  private bool Run(ResultKeyAction action, MainWindowViewModel viewModel, ListBox list)
  {
    SearchViewModel search = viewModel.Search;
    SearchResultItem? focused = list.SelectedItem as SearchResultItem;
    switch (action)
    {
      case ResultKeyAction.Open:
        return OpenSelectedResult();
      case ResultKeyAction.OpenBeside when focused is not null:
        viewModel.OpenResultBesideCommand.Execute(focused);
        return true;
      case ResultKeyAction.OpenInNewWindow when focused is not null:
        viewModel.OpenResultInNewWindowCommand.Execute(focused);
        return true;
      case ResultKeyAction.Tick or ResultKeyAction.TickRange when focused is not null:
        // UI-26: Space ticks the focused row (Shift+Space the range from the last ticked row).
        search.ToggleSelection(focused, extendRange: action == ResultKeyAction.TickRange);
        return true;
      case ResultKeyAction.TickAll:
        search.SelectAllCommand.Execute(null);
        return true;
      case ResultKeyAction.ClearTicks:
        // With nothing ticked, the last change of one result keeps its Undo.
        if (search.HasSelection)
        {
          search.ClearSelectionCommand.Execute(null);
        }

        return true;
      case ResultKeyAction.Tag:
        PlacePickers(list);
        search.TagTargetsCommand.Execute(focused);
        return true;
      case ResultKeyAction.SetType:
        PlacePickers(list);
        search.SetTypeOfTargetsCommand.Execute(focused);
        return true;
      case ResultKeyAction.SetStatus:
        PlacePickers(list);
        search.SetStatusOfTargetsCommand.Execute(focused);
        return true;
      case ResultKeyAction.AddLastTag:
        PlacePickers(list);
        search.AddLastTagCommand.Execute(focused);
        return true;
      case ResultKeyAction.Undo:
        search.Bulk.UndoCommand.Execute(null);
        return true;
      case ResultKeyAction.Dismiss when search.DismissFilters():
        return true;
      case ResultKeyAction.Dismiss when search.Preview.IsOpen:
        search.ClosePreviewCommand.Execute(null);
        return true;
      default:
        return false;
    }
  }

  // The pickers open at the focused row, scrolled into view.
  private void PlacePickers(ListBox list)
  {
    if (list.SelectedIndex >= 0)
    {
      list.ScrollIntoView(list.SelectedIndex);
    }

    _pickerRow = list.SelectedIndex >= 0 ? list.ContainerFromIndex(list.SelectedIndex) : null;
    UpdatePickerTargets();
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