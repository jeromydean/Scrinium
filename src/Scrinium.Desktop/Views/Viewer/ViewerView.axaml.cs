using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Views.Viewer;

/// <summary>
/// The viewer area (UI-16): toolbar, thumbnail strip and page. Its data context is a
/// <see cref="MainWindowViewModel"/>. The code-behind only turns the viewer's keys (in the panel and
/// in the page) into the viewer's commands and keeps the current thumbnail in view.
/// </summary>
public sealed partial class ViewerView : UserControl
{
  private ViewerViewModel? _observedViewer;

  public ViewerView()
  {
    InitializeComponent();
    ViewerPanel.KeyDown += OnViewerKeyDown;
    PageView.PageKeyPressed += OnPageKeyPressed;
  }

  private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

  /// <summary>Gives the keyboard focus to the viewer, so its keys flip pages.</summary>
  public void FocusViewer()
  {
    ViewerPanel.Focus();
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
  private void OnViewerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(ViewerViewModel.CurrentIndex)
      || _observedViewer is not { IsOpen: true } viewer
      || viewer.CurrentIndex >= viewer.Thumbnails.Count)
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
}