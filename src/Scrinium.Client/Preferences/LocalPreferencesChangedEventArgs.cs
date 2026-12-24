namespace Scrinium.Client.Preferences;

/// <summary>What <see cref="LocalPreferencesService.Changed"/> reports: the preferences before and after a change.</summary>
public sealed class LocalPreferencesChangedEventArgs : EventArgs
{
  /// <summary>Creates the arguments.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public LocalPreferencesChangedEventArgs(LocalPreferences previous, LocalPreferences current)
  {
    ArgumentNullException.ThrowIfNull(previous);
    ArgumentNullException.ThrowIfNull(current);
    Previous = previous;
    Current = current;
  }

  /// <summary>The preferences before the change.</summary>
  public LocalPreferences Previous { get; }

  /// <summary>The preferences after the change.</summary>
  public LocalPreferences Current { get; }
}