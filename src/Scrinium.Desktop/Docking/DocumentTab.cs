using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Dock.Model.Mvvm.Controls;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Documents;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// One open document's tab (DOCK-1). It owns the document's view (<see cref="DocumentTabView"/>),
/// created the first time the dock shows the tab and kept until the tab is closed, so its page's web
/// view survives tab switches, splits and floating windows. Its title follows the document's.
/// </summary>
public sealed class DocumentTab : Document, IDockableView
{
  private readonly Func<DocumentViewModel, DocumentTabView> _createView;
  private DocumentTabView? _view;
  private string _fullTitle;

  /// <param name="document">The open document.</param>
  /// <param name="createView">Creates the document's view, once.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTab(DocumentViewModel document, Func<DocumentViewModel, DocumentTabView> createView)
  {
    ArgumentNullException.ThrowIfNull(document);
    ArgumentNullException.ThrowIfNull(createView);
    Document = document;
    _createView = createView;
    Id = document.BundleId.ToString("N", CultureInfo.InvariantCulture);
    Title = document.Title;
    _fullTitle = document.FullTitle;
    CanPin = false;
    Document.PropertyChanged += OnDocumentPropertyChanged;
  }

  /// <summary>What the tab's context menu shows and does (UI-19); <c>null</c> for no menu.</summary>
  public ITabMenu? Menu { get; init; }

  /// <summary>The document's full title, the tab's tooltip (UI-14): "Lease agreement" for the tab "10423 · Lease agreement".</summary>
  public string FullTitle
  {
    get => _fullTitle;
    private set => SetProperty(ref _fullTitle, value);
  }

  /// <summary>The open document this tab shows.</summary>
  public DocumentViewModel Document { get; }

  /// <summary>The document's view, or <c>null</c> while the dock hasn't shown the tab yet.</summary>
  public DocumentTabView? CreatedView => _view;

  /// <inheritdoc />
  public Control View => _view ??= _createView(Document);

  /// <summary>
  /// The tab was closed: stops following the document and frees the page's web view (the view is
  /// detached by now).
  /// </summary>
  public Task ReleaseAsync()
  {
    Document.PropertyChanged -= OnDocumentPropertyChanged;
    return _view?.ReleaseAsync() ?? Task.CompletedTask;
  }

  private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(DocumentViewModel.Title))
    {
      Title = Document.Title;
    }
    else if (e.PropertyName == nameof(DocumentViewModel.FullTitle))
    {
      FullTitle = Document.FullTitle;
    }
  }
}