using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>The top bar: workspace, the global search box, upload, notifications and the user.</summary>
public sealed partial class TopBar : UserControl
{
  /// <summary>Creates the bar.</summary>
  public TopBar() => AvaloniaXamlLoader.Load(this);

  /// <summary>The text shown in the search box; empty shows the placeholder.</summary>
  public string Query
  {
    get => this.FindControl<TextBlock>("QueryText")?.Text ?? string.Empty;
    set
    {
      if (this.FindControl<TextBlock>("QueryText") is { } query && this.FindControl<TextBlock>("PlaceholderText") is { } placeholder)
      {
        query.Text = value;
        placeholder.IsVisible = string.IsNullOrEmpty(value);
      }
    }
  }
}