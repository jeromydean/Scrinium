using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Shell;

/// <summary>The top bar (UI-16). Its data context is the main window's view model.</summary>
public sealed partial class TopBar : UserControl
{
  public TopBar()
  {
    InitializeComponent();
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
}