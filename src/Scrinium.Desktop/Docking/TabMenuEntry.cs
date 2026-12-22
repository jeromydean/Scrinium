namespace Scrinium.Desktop.Docking;

/// <summary>One entry of a document tab's menu (UI-19).</summary>
/// <param name="Action">What it does.</param>
/// <param name="Header">Its text.</param>
/// <param name="IsEnabled">Whether it can be chosen.</param>
public sealed record TabMenuEntry(TabMenuAction Action, string Header, bool IsEnabled = true)
{
  /// <summary>The menu item's name, for tests and the live check: e.g. <c>TabMenuMoveBeside</c>.</summary>
  public string Name => "TabMenu" + Action;
}