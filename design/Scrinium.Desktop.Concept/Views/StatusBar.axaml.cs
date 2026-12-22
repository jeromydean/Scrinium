using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>The status bar: connection, index freshness, processing and session.</summary>
public sealed partial class StatusBar : UserControl
{
  /// <summary>Creates the bar.</summary>
  public StatusBar() => AvaloniaXamlLoader.Load(this);
}