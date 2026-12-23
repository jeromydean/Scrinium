namespace Scrinium.Client.Help;

/// <summary>The keyboard shortcuts of one part of the app (HELP-1).</summary>
/// <param name="Title">Where they work, e.g. "Anywhere".</param>
/// <param name="Shortcuts">The shortcuts, in the order shown.</param>
public sealed record KeyboardShortcutGroup(string Title, IReadOnlyList<KeyboardShortcut> Shortcuts);