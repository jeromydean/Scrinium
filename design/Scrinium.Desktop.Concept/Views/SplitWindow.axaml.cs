using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept.Views;

/// <summary>Concept: two documents docked side by side; optionally mid-drag with the docking guide.</summary>
public sealed partial class SplitWindow : Window
{
  /// <summary>Creates the window.</summary>
  public SplitWindow() => AvaloniaXamlLoader.Load(this);

  /// <summary>Shows a tab being dragged and the docking guide over the right pane.</summary>
  public bool Dragging
  {
    get => this.FindControl<Panel>("DockGuide")?.IsVisible == true;
    set
    {
      if (this.FindControl<Panel>("DockGuide") is { } guide && this.FindControl<Canvas>("DragLayer") is { } drag && this.FindControl<TextBlock>("LeftSecondTab") is { } tab)
      {
        guide.IsVisible = value;
        drag.IsVisible = value;
        tab.Opacity = value ? 0.4 : 1;
      }
    }
  }
}