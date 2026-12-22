using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// One open document's view (DOCK-1): toolbar, thumbnail strip and page. Its data context is the
/// document's <see cref="DocumentViewModel"/>. It is created once per open document and lives until
/// the tab closes (<see cref="ReleaseAsync"/>). The code-behind only turns the page keys (in the
/// panel and in the web page) into the document's commands, sends Escape back to the search tab, and
/// keeps the current thumbnail in view.
/// </summary>
public sealed partial class DocumentTabView : UserControl
{
  private readonly DocumentViewModel? _document;
  private readonly DocumentWorkspaceViewModel? _workspace;

  /// <summary>Creates an empty view (XAML previewer only).</summary>
  public DocumentTabView()
  {
    InitializeComponent();
    ViewerPanel.KeyDown += OnViewerKeyDown;
    PageView.PageKeyPressed += OnPageKeyPressed;
  }

  /// <param name="document">The open document.</param>
  /// <param name="workspace">The open documents, for Escape (back to the search tab).</param>
  /// <param name="webViewFactory">Creates the page's web view (<see cref="PdfPageView.WebViewFactory"/>).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTabView(DocumentViewModel document, DocumentWorkspaceViewModel workspace, Func<NativeWebView?> webViewFactory)
    : this()
  {
    ArgumentNullException.ThrowIfNull(document);
    ArgumentNullException.ThrowIfNull(workspace);
    ArgumentNullException.ThrowIfNull(webViewFactory);
    _document = document;
    _workspace = workspace;
    PageView.WebViewFactory = webViewFactory;
    DataContext = document;
    document.PropertyChanged += OnDocumentPropertyChanged;
  }

  /// <summary>The document this view shows, or <c>null</c> for the previewer's empty view.</summary>
  public DocumentViewModel? Document => _document;

  /// <summary>The page area (for the docking check's diagnostics).</summary>
  public PdfPageView Page => PageView;

  /// <summary>Gives the keyboard focus to the document, so its keys flip pages.</summary>
  public void FocusViewer()
  {
    ViewerPanel.Focus();
  }

  /// <summary>The tab was closed: stops following the document and frees the page's web view.</summary>
  public Task ReleaseAsync()
  {
    if (_document is not null)
    {
      _document.PropertyChanged -= OnDocumentPropertyChanged;
    }

    return PageView.ReleaseAsync();
  }

  private void OnViewerKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.KeyModifiers == KeyModifiers.None && Run(ViewerKeys.FromKey(e.Key)))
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
    if (_document is null || _workspace is null)
    {
      return false;
    }

    if (action == ViewerKeyAction.BackToSearch)
    {
      _workspace.ActivateSearch();
      return true;
    }

    ICommand? command = action switch
    {
      ViewerKeyAction.Previous => _document.PreviousCommand,
      ViewerKeyAction.Next => _document.NextCommand,
      ViewerKeyAction.First => _document.FirstCommand,
      ViewerKeyAction.Last => _document.LastCommand,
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
  private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(DocumentViewModel.CurrentIndex)
      || _document is null
      || _document.CurrentIndex >= _document.Thumbnails.Count)
    {
      return;
    }

    int index = _document.CurrentIndex;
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