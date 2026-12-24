using System.ComponentModel;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// The file metadata window (UI-42), one per document: a sortable grid of every key with a find box. It isn't modal,
/// copies the selected rows with Copy or Ctrl+C, and closes with Esc or when the person is signed out.
/// </summary>
public sealed partial class FileMetadataWindow : Window
{
  private const int FileColumn = 0;

  private FileMetadataViewModel? _metadata;
  private DataGridCollectionView? _view;
  private MainWindowViewModel? _shell;

  public FileMetadataWindow()
  {
    InitializeComponent();
  }

  /// <summary>
  /// Shows a document's file metadata: brings its window to the front when one is open, else opens one owned by the main
  /// window (<paramref name="source"/> may be a floating one).
  /// </summary>
  /// <param name="source">The window the person clicked in.</param>
  /// <param name="inspector">The document's inspector.</param>
  /// <returns>The window, or <c>null</c> when the files have no metadata.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static FileMetadataWindow? Open(Window source, InspectorViewModel inspector)
  {
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(inspector);
    Window owner = source;
    while (owner.Owner is Window parent)
    {
      owner = parent;
    }

    FileMetadataWindow? open = owner.OwnedWindows.OfType<FileMetadataWindow>()
      .FirstOrDefault(w => w.DataContext is FileMetadataViewModel shown && shown.BundleId == inspector.BundleId);
    if (open is not null)
    {
      if (open.WindowState == WindowState.Minimized)
      {
        open.WindowState = WindowState.Normal;
      }

      open.Activate();
      return open;
    }

    if (inspector.CreateFileMetadata() is not { } metadata)
    {
      return null;
    }

    FileMetadataWindow window = new() { DataContext = metadata, RequestedThemeVariant = owner.RequestedThemeVariant };
    window.Show(owner);
    return window;
  }

  /// <summary>Puts the selected rows on the clipboard, in the order the grid shows them (Copy, and Ctrl+C in the grid).</summary>
  public async Task CopySelectedAsync()
  {
    if (_view is null || Clipboard is not IClipboard clipboard)
    {
      return;
    }

    HashSet<FileMetadataRow> selected = new(MetadataGrid.SelectedItems.OfType<FileMetadataRow>(), ReferenceEqualityComparer.Instance);
    List<FileMetadataRow> rows = _view.OfType<FileMetadataRow>().Where(selected.Contains).ToList();
    if (rows.Count > 0)
    {
      await clipboard.SetTextAsync(FileMetadataViewModel.CopyText(rows));
    }
  }

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    StopFollowingFind();
    if (DataContext is FileMetadataViewModel metadata)
    {
      _metadata = metadata;
      _view = new DataGridCollectionView(metadata.Rows) { Filter = row => row is FileMetadataRow shown && metadata.Matches(shown) };
      MetadataGrid.Columns[FileColumn].IsVisible = metadata.HasSeveralFiles;
      MetadataGrid.ItemsSource = _view;

      // The view makes its first row the current one, which selects it.
      MetadataGrid.SelectedItem = null;
      metadata.PropertyChanged += OnMetadataPropertyChanged;
    }
  }

  protected override void OnOpened(EventArgs e)
  {
    base.OnOpened(e);
    if (Owner is Window { DataContext: MainWindowViewModel shell })
    {
      _shell = shell;
      shell.PropertyChanged += OnShellPropertyChanged;
    }

    MetadataFindBox.Focus();
  }

  protected override void OnClosed(EventArgs e)
  {
    StopFollowingFind();
    if (_shell is not null)
    {
      _shell.PropertyChanged -= OnShellPropertyChanged;
      _shell = null;
    }

    base.OnClosed(e);
  }

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (e.Handled)
    {
      return;
    }

    if (e.Key == Key.Escape)
    {
      Close();
      e.Handled = true;
    }
    else if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && MetadataGrid.IsKeyboardFocusWithin)
    {
      _ = CopySelectedAsync();
      e.Handled = true;
    }
  }

  private void StopFollowingFind()
  {
    if (_metadata is not null)
    {
      _metadata.PropertyChanged -= OnMetadataPropertyChanged;
      _metadata = null;
    }

    _view = null;
  }

  private void OnMetadataPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(FileMetadataViewModel.FindText))
    {
      // A refreshed view selects another row when the selected one is filtered out.
      FileMetadataRow? selected = _metadata?.SelectedRow;
      _view?.Refresh();
      MetadataGrid.SelectedItem = selected is not null && _metadata?.Matches(selected) == true ? selected : null;
    }
  }

  private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(MainWindowViewModel.IsSignedIn) && _shell is { IsSignedIn: false })
    {
      Close();
    }
  }

  private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
  {
    if (_metadata is not null)
    {
      _metadata.SelectedRow = MetadataGrid.SelectedItem as FileMetadataRow;
    }
  }

  // async void: an event handler.
  private async void OnCopyClick(object? sender, RoutedEventArgs e) => await CopySelectedAsync();
}