using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Storage;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The main window: the shell (navigation rail, top bar, status bar) around the area views (search,
/// viewer, uploads pane). Its data context is a <see cref="MainWindowViewModel"/>, which every view
/// inherits. The code-behind only turns drops into uploads, shows the drop overlay while files are
/// dragged over the window, moves the focus to the search box on Ctrl+K, moves the keyboard focus
/// between the results and the viewer, and maximizes the window on screens smaller than its size.
/// </summary>
public sealed partial class MainWindow : Window
{
  private ViewerViewModel? _observedViewer;

  public MainWindow()
  {
    InitializeComponent();
    AddHandler(DragDrop.DragEnterEvent, OnDragOver);
    AddHandler(DragDrop.DragOverEvent, OnDragOver);
    AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
    AddHandler(DragDrop.DropEvent, OnDrop);

    // Tunnel: Ctrl+K works wherever the focus is, before a focused control can take the key.
    AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
  }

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

  /// <summary><c>true</c> for the key press that moves the focus to the search box: Ctrl+K.</summary>
  public static bool IsFocusSearchGesture(Key key, KeyModifiers modifiers) =>
    key == Key.K && modifiers == KeyModifiers.Control;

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

  private void OnWindowKeyDown(object? sender, KeyEventArgs e)
  {
    if (IsFocusSearchGesture(e.Key, e.KeyModifiers) && TopBarArea.FocusSearchBox())
    {
      e.Handled = true;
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

  // Opening the viewer gives it the keyboard focus, so the keys flip pages; closing gives the focus
  // back to the results.
  private void OnViewerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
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
          ViewerArea.FocusViewer();
        }
        else
        {
          SearchArea.FocusResults();
        }
      },
      DispatcherPriority.Input);
  }
}