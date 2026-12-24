namespace Scrinium.Client.Preferences;

/// <summary>Reads and writes the desktop app's choices kept on this machine (UI-30).</summary>
public interface ILocalPreferencesStore
{
  /// <summary>
  /// Reads the saved choices, or <see cref="LocalPreferences.Default"/> when none can be read. Called once, before
  /// the window opens; it never throws.
  /// </summary>
  LocalPreferences Load();

  /// <summary>Saves the choices. A failure is logged and otherwise ignored: a lost preference must not break the app.</summary>
  /// <param name="preferences">The choices to keep.</param>
  /// <param name="ct">Cancels the write.</param>
  /// <exception cref="ArgumentNullException"><paramref name="preferences"/> is null.</exception>
  Task SaveAsync(LocalPreferences preferences, CancellationToken ct = default);
}