using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: settings, users and groups with permissions per group.</summary>
public sealed partial class UsersWindow : Window
{
  /// <summary>Creates the window.</summary>
  public UsersWindow() => AvaloniaXamlLoader.Load(this);
}