using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: tag administration with access rules, automatic assignment and retention.</summary>
public sealed partial class TagsWindow : Window
{
  /// <summary>Creates the window.</summary>
  public TagsWindow() => AvaloniaXamlLoader.Load(this);
}