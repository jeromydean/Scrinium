using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: the search screen with facets, bulk actions and a preview pane.</summary>
public sealed partial class SearchWindow : Window
{
  /// <summary>Creates the window.</summary>
  public SearchWindow() => AvaloniaXamlLoader.Load(this);
}