using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search area (UI-17): the filter panel, the results header and rows, the preview pane and the
/// empty states. Its data context is a <see cref="MainWindowViewModel"/>. The code-behind only loads
/// the next page near the end of the list, tells the view model which rows are on screen (their
/// thumbnails load only then, UI-10), opens the selected result on a double-click or Enter, and
/// closes the preview on Escape.
/// </summary>
public sealed partial class SearchView : UserControl
{
  public SearchView()
  {
    InitializeComponent();
    ResultsList.AddHandler(ScrollViewer.ScrollChangedEvent, OnResultsScrolled);
    ResultsList.DoubleTapped += OnResultDoubleTapped;
    ResultsList.ContainerPrepared += OnResultContainerPrepared;
    ResultsList.ContainerClearing += OnResultContainerClearing;

    // Tunnel: the list would otherwise take Enter for itself.
    ResultsList.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  /// <summary>Creates the preview's web view (see <see cref="Viewer.PdfPageView.WebViewFactory"/>).</summary>
  public Func<NativeWebView?> PreviewWebViewFactory
  {
    get => PreviewArea.PreviewPageView.WebViewFactory;
    set => PreviewArea.PreviewPageView.WebViewFactory = value;
  }

  /// <summary>Gives the keyboard focus to the selected result row (the first when none is selected).</summary>
  public void FocusResults()
  {
    // The list's rows take the focus, not the list itself.
    int row = Math.Max(ResultsList.SelectedIndex, 0);
    (ResultsList.ContainerFromIndex(row) ?? (Control)ResultsList).Focus();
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
    if (ResultsList.Items.Count > e.Index
      && ResultsList.Items[e.Index] is SearchResultItem item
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

  private void OnResultsKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.Enter && OpenSelectedResult())
    {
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
    if (ResultsList.SelectedItem is not SearchResultItem item || ViewModel is not { } viewModel)
    {
      return false;
    }

    viewModel.OpenResultCommand.Execute(item);
    return true;
  }
}