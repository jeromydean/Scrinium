namespace Scrinium.Client.Preferences;

/// <summary>The top bar's one-click theme switch (PREF-1): it flips the theme shown now.</summary>
public static class ThemeToggle
{
  /// <summary>Returns the theme a click chooses: Light when the window shows dark, otherwise Dark.</summary>
  /// <param name="shownDark"><c>true</c> when the window shows the dark theme now (also under Match system).</param>
  public static ThemePreference Next(bool shownDark) => shownDark ? ThemePreference.Light : ThemePreference.Dark;
}