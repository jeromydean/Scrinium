using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search area (UI-16): filters, results and their empty states. Its data context is a
/// <see cref="MainWindowViewModel"/>. The code-behind only loads the next page near the end of the
/// list and opens the selected result on a double-click or Enter.
/// </summary>
public sealed partial class SearchView : UserControl
{
  public SearchView()
  {
    InitializeComponent();
    ResultsList.AddHandler(ScrollViewer.ScrollChangedEvent, OnResultsScrolled);
    ResultsList.DoubleTapped += OnResultDoubleTapped;

    // Tunnel: the list would otherwise take Enter for itself.
    ResultsList.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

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