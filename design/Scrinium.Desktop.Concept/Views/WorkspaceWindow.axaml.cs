using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: several documents open as tabs, one shown with its inspector.</summary>
public sealed partial class WorkspaceWindow : Window
{
  /// <summary>Creates the window.</summary>
  public WorkspaceWindow() => AvaloniaXamlLoader.Load(this);
}