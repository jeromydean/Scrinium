namespace Scrinium.Desktop.Views;

/// <summary>What a key press does to the tabs (DOCK-1); see <see cref="MainWindow.TabGestureOf"/>.</summary>
public enum TabGesture
{
  /// <summary>The key press does nothing to the tabs.</summary>
  None,

  /// <summary>Close the active document (Ctrl+W, Ctrl+F4).</summary>
  CloseActive,

  /// <summary>Activate the next tab (Ctrl+Tab).</summary>
  Next,

  /// <summary>Activate the previous tab (Ctrl+Shift+Tab).</summary>
  Previous,
}