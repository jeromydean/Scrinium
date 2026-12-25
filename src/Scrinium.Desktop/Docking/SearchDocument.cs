using System.ComponentModel;
using Avalonia.Controls;
using Dock.Model.Mvvm.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// The search tab (DOCK-1): the dock's first document, which can't be closed, dragged or floated.
/// Its tab is never drawn (UI-44, <see cref="TabVisibility"/>): the rail's Search shows it. Its title follows the search (<see cref="SearchViewModel.TabTitle"/>, e.g. <c>"harbor street" · 1,284</c>).
/// </summary>
public sealed class SearchDocument : Document, IDockableView
{
  /// <summary>The search tab's dock id.</summary>
  public const string DockId = "Search";

  private readonly SearchViewModel _search;

  /// <param name="view">The search screen, created once by the main window.</param>
  /// <param name="search">The search whose title the tab shows.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchDocument(Control view, SearchViewModel search)
  {
    ArgumentNullException.ThrowIfNull(view);
    ArgumentNullException.ThrowIfNull(search);
    View = view;
    _search = search;
    Id = DockId;
    Title = search.TabTitle;
    CanClose = false;
    CanFloat = false;
    CanDrag = false;
    CanPin = false;
    _search.PropertyChanged += OnSearchPropertyChanged;
  }

  /// <inheritdoc />
  public Control View { get; }

  /// <summary>Stops following the search's title.</summary>
  public void Detach() => _search.PropertyChanged -= OnSearchPropertyChanged;

  private void OnSearchPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SearchViewModel.TabTitle))
    {
      Title = _search.TabTitle;
    }
  }
}