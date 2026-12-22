using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search's preview pane (UI-17). Its data context is a <see cref="MainWindowViewModel"/>. The
/// code-behind only tells the search which entries of the Hits tab are on screen (UI-18), so only
/// their thumbnails load.
/// </summary>
public sealed partial class PreviewPane : UserControl
{
  public PreviewPane()
  {
    InitializeComponent();
    PreviewHitsList.ContainerPrepared += OnHitPrepared;
    PreviewHitsList.ContainerClearing += OnHitClearing;
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  private void OnHitPrepared(object? sender, ContainerPreparedEventArgs e)
  {
    if (ViewModel is { } viewModel && e.Index < viewModel.Search.Preview.Hits.Count)
    {
      viewModel.Search.ShowThumbnail(viewModel.Search.Preview.Hits[e.Index]);
    }
  }

  private void OnHitClearing(object? sender, ContainerClearingEventArgs e)
  {
    if (ViewModel is { } viewModel && e.Container.DataContext is ThumbnailItem item)
    {
      viewModel.Search.HideThumbnail(item);
    }
  }
}