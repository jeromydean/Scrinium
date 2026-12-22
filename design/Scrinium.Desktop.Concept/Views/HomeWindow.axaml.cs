using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: the home dashboard of widgets (saved searches, tasks, uploads, figures).</summary>
public sealed partial class HomeWindow : Window
{
  /// <summary>Creates the window.</summary>
  public HomeWindow() => AvaloniaXamlLoader.Load(this);
}