using Avalonia;
using Avalonia.Styling;
using Scrinium.Client.Preferences;

namespace Scrinium.Desktop;

/// <summary>
/// Applies the person's theme (PREF-1) to the whole application, so every window, dialog, floating dock window and
/// flyout follows it. A window-level <see cref="StyledElement"/> theme left at <c>null</c> falls back to it.
/// </summary>
public static class AppTheme
{
  /// <summary>Returns Avalonia's theme variant for <paramref name="theme"/>; Match system is <see cref="ThemeVariant.Default"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="theme"/> isn't a defined value.</exception>
  public static ThemeVariant ToVariant(ThemePreference theme) => theme switch
  {
    ThemePreference.System => ThemeVariant.Default,
    ThemePreference.Light => ThemeVariant.Light,
    ThemePreference.Dark => ThemeVariant.Dark,
    _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unknown theme."),
  };

  /// <summary>Sets <paramref name="application"/>'s requested theme to <paramref name="theme"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="application"/> is null.</exception>
  public static void Apply(Application application, ThemePreference theme)
  {
    ArgumentNullException.ThrowIfNull(application);
    application.RequestedThemeVariant = ToVariant(theme);
  }
}