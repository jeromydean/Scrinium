using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Scrinium.Desktop.Views.Help;

/// <summary>The Help menu's keyboard shortcuts (HELP-1). Esc or Close closes it.</summary>
public sealed partial class KeyboardShortcutsWindow : Window
{
  public KeyboardShortcutsWindow()
  {
    InitializeComponent();
  }

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!e.Handled && e.Key == Key.Escape)
    {
      Close();
      e.Handled = true;
    }
  }

  private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}