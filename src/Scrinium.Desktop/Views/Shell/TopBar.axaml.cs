using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Scrinium.Desktop.Views.Shell;

/// <summary>
/// The top bar (UI-16). Its data context is the main window's view model. The code-behind only moves
/// the focus to the search box (Ctrl+K) and opens the syntax help on F1 in the search box (UI-15).
/// </summary>
public sealed partial class TopBar : UserControl
{
  public TopBar()
  {
    InitializeComponent();
    SearchBox.AddHandler(KeyDownEvent, OnSearchBoxKeyDown, RoutingStrategies.Tunnel);
  }

  /// <summary>Moves the keyboard focus to the search box and selects its text (Ctrl+K).</summary>
  /// <returns><c>true</c> when the box took the focus; <c>false</c> while it is disabled (signed out).</returns>
  public bool FocusSearchBox()
  {
    if (!SearchBox.Focus())
    {
      return false;
    }

    SearchBox.SelectAll();
    return true;
  }

  /// <summary>Opens the search syntax help under its button.</summary>
  public void ShowSearchHelp()
  {
    SearchHelpButton.Flyout?.ShowAt(SearchHelpButton);
  }

  private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.F1)
    {
      ShowSearchHelp();
      e.Handled = true;
    }
  }
}