using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Storage;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The main window. Its data context is a <see cref="MainWindowViewModel"/>. The code-behind only
/// turns scrolling and drops into the view model's commands.
/// </summary>
public sealed partial class MainWindow : Window
{
  public MainWindow()
  {
    InitializeComponent();
    AddHandler(DragDrop.DragOverEvent, OnDragOver);
    AddHandler(DragDrop.DropEvent, OnDrop);
    ResultsList.AddHandler(ScrollViewer.ScrollChangedEvent, OnResultsScrolled);
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  /// <summary>
  /// <c>true</c> when the visible part of a list is within one viewport height of its end, which is
  /// when the next page is loaded.
  /// </summary>
  public static bool IsNearEnd(double offset, double viewport, double extent) =>
    offset + viewport >= extent - viewport;

  private static bool CanTakeDrop(MainWindowViewModel? viewModel, DragEventArgs e) =>
    viewModel is { CanUseDocuments: true } && e.DataTransfer.Contains(DataFormat.File);

  private void OnDragOver(object? sender, DragEventArgs e)
  {
    e.DragEffects = CanTakeDrop(ViewModel, e) ? DragDropEffects.Copy : DragDropEffects.None;
  }

  // async void: an event handler. Failures reading a file are reported per file by the view model.
  private async void OnDrop(object? sender, DragEventArgs e)
  {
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

  private void OnResultsScrolled(object? sender, ScrollChangedEventArgs e)
  {
    if (e.Source is ScrollViewer scroll
      && ViewModel is { } viewModel
      && IsNearEnd(scroll.Offset.Y, scroll.Viewport.Height, scroll.Extent.Height))
    {
      viewModel.Search.LoadMoreCommand.Execute(null);
    }
  }
}