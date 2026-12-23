namespace Scrinium.Client.Help;

/// <summary>One key press and what it does (HELP-1).</summary>
/// <param name="Keys">The keys as shown, e.g. "Ctrl+K".</param>
/// <param name="Action">What they do, e.g. "Go to the search box".</param>
public sealed record KeyboardShortcut(string Keys, string Action);