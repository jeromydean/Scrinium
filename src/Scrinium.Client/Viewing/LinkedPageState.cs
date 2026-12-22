namespace Scrinium.Client.Viewing;

/// <summary>What linked paging (UI-19) needs to know about one open document.</summary>
/// <param name="Index">Its current 0-based page.</param>
/// <param name="PageCount">How many pages it has; 0 while its sheet list hasn't arrived.</param>
/// <param name="IsShown">Whether it is the selected tab of a pane.</param>
/// <param name="IsLinked">Whether its Link pages toggle is on.</param>
public readonly record struct LinkedPageState(int Index, int PageCount, bool IsShown, bool IsLinked);