namespace Scrinium.Client.Preferences;

/// <summary>Which theme the desktop app uses (PREF-1).</summary>
public enum ThemePreference
{
  /// <summary>Follows the operating system's light or dark setting (the default).</summary>
  System,

  /// <summary>Always light.</summary>
  Light,

  /// <summary>Always dark.</summary>
  Dark,
}