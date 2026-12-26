namespace Scrinium.Client.ViewModels;

/// <summary>What the main window shows right of the rail (UI-20).</summary>
public enum AppArea
{
  /// <summary>The dock: the search tab and the open documents.</summary>
  Search,

  /// <summary>Home (UI-23a).</summary>
  Home,

  /// <summary>The Processing screen.</summary>
  Processing,

  /// <summary>The Settings area (ADMIN-1): System status and Search index.</summary>
  Settings,

  /// <summary>The Preferences screen (PREF-1).</summary>
  Preferences,
}