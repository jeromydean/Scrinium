using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Storage;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The main window. Its data context is a <see cref="MainWindowViewModel"/>. The code-behind only
/// turns scrolling, drops, double-clicks and viewer keys into the view model's commands, shows the
/// drop overlay while files are dragged over the window, moves the
/// keyboard focus between the results and the viewer, and keeps the current thumbnail in view.
/// </summary>
public sealed partial class MainWindow : Window
{
  public MainWindow()
  {
    InitializeComponent();
    AddHandler(DragDrop.DragEnterEvent, OnDragOver);
    AddHandler(DragDrop.DragOverEvent, OnDragOver);
    AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
    AddHandler(DragDrop.DropEvent, OnDrop);
    ResultsList.AddHandler(ScrollViewer.ScrollChangedEvent, OnResultsScrolled);
    ResultsList.DoubleTapped += OnResultDoubleTapped;

    // Tunnel: the list would otherwise take Enter for itself.
    ResultsList.AddHandler(KeyDownEvent, OnResultsKeyDown, RoutingStrategies.Tunnel);
    ViewerPanel.KeyDown += OnViewerKeyDown;
    PageView.PageKeyPressed += OnPageKeyPressed;
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  private ViewerViewModel? _observedViewer;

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

  private void OnResultsScrolled(object? sender, ScrollChangedEventArgs e)
  {
    if (e.Source is ScrollViewer scroll
      && ViewModel is { } viewModel
      && IsNearEnd(scroll.Offset.Y, scroll.Viewport.Height, scroll.Extent.Height))
    {
      viewModel.Search.LoadMoreCommand.Execute(null);
    }
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    if (_observedViewer is not null)
    {
      _observedViewer.PropertyChanged -= OnViewerPropertyChanged;
    }

    _observedViewer = ViewModel?.Viewer;
    if (_observedViewer is not null)
    {
      _observedViewer.PropertyChanged += OnViewerPropertyChanged;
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

  private void OnViewerKeyDown(object? sender, KeyEventArgs e)
  {
    if (Run(ViewerKeys.FromKey(e.Key)))
    {
      e.Handled = true;
    }
  }

  private void OnPageKeyPressed(object? sender, PageKeyEventArgs e)
  {
    Run(ViewerKeys.FromBrowserKey(e.Key));
  }

  private bool Run(ViewerKeyAction action)
  {
    if (ViewModel?.Viewer is not { IsOpen: true } viewer)
    {
      return false;
    }

    ICommand? command = action switch
    {
      ViewerKeyAction.Previous => viewer.PreviousCommand,
      ViewerKeyAction.Next => viewer.NextCommand,
      ViewerKeyAction.First => viewer.FirstCommand,
      ViewerKeyAction.Last => viewer.LastCommand,
      ViewerKeyAction.Close => viewer.CloseCommand,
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

  // Keeps the current page's thumbnail visible when the page changes by buttons or keys.
  private void ScrollCurrentThumbnailIntoView()
  {
    if (_observedViewer is not { IsOpen: true } viewer || viewer.CurrentIndex >= viewer.Thumbnails.Count)
    {
      return;
    }

    int index = viewer.CurrentIndex;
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

  // Opening the viewer gives it the keyboard focus, so the keys flip pages; closing gives the focus
  // back to the results.
  private void OnViewerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(ViewerViewModel.CurrentIndex))
    {
      ScrollCurrentThumbnailIntoView();
      return;
    }

    if (e.PropertyName != nameof(ViewerViewModel.IsOpen))
    {
      return;
    }

    bool opened = _observedViewer is { IsOpen: true };
    Dispatcher.UIThread.Post(
      () =>
      {
        if (opened)
        {
          ViewerPanel.Focus();
        }
        else
        {
          // The list's rows take the focus, not the list itself.
          int row = Math.Max(ResultsList.SelectedIndex, 0);
          (ResultsList.ContainerFromIndex(row) ?? (Control)ResultsList).Focus();
        }
      },
      DispatcherPriority.Input);
  }
}