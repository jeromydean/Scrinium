using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: uploads moving through the processing pipeline, with failures explained.</summary>
public sealed partial class ProcessingWindow : Window
{
  /// <summary>Creates the window.</summary>
  public ProcessingWindow() => AvaloniaXamlLoader.Load(this);
}