namespace Scrinium.Client.Preferences;

/// <summary>
/// Owns the machine's preferences (PREF-1): it loads the file once, holds the current value, and every change is a
/// read-modify-write through <see cref="Update"/>. Saves run one at a time, and each writes the latest value, so rapid
/// changes end with the last one on disk. No other class talks to <see cref="ILocalPreferencesStore"/>.
/// </summary>
public sealed class LocalPreferencesService
{
  private readonly ILocalPreferencesStore _store;

  // The value the last finished or running save wrote; a queued save that would write it again does nothing.
  private LocalPreferences _written;

  /// <summary>Creates the service and loads the preferences.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="store"/> is null.</exception>
  public LocalPreferencesService(ILocalPreferencesStore store)
  {
    ArgumentNullException.ThrowIfNull(store);
    _store = store;
    Current = store.Load().Normalized();
    _written = Current;
  }

  /// <summary>The current preferences.</summary>
  public LocalPreferences Current { get; private set; }

  /// <summary>The chain of saves, for tests; it never faults (the store logs and ignores write failures).</summary>
  public Task PendingSave { get; private set; } = Task.CompletedTask;

  /// <summary>Raised once per change, on the thread that called <see cref="Update"/>.</summary>
  public event EventHandler<LocalPreferencesChangedEventArgs>? Changed;

  /// <summary>
  /// Changes the preferences: applies <paramref name="change"/> to <see cref="Current"/>, raises <see cref="Changed"/> and
  /// saves. A change that gives the same value does nothing. Called on the UI thread.
  /// </summary>
  /// <param name="change">Returns the new value from the current one.</param>
  /// <exception cref="ArgumentNullException"><paramref name="change"/> is null.</exception>
  public void Update(Func<LocalPreferences, LocalPreferences> change)
  {
    ArgumentNullException.ThrowIfNull(change);
    LocalPreferences previous = Current;
    LocalPreferences next = change(previous).Normalized();
    if (next == previous)
    {
      return;
    }

    Current = next;
    Changed?.Invoke(this, new LocalPreferencesChangedEventArgs(previous, next));
    PendingSave = SaveAfterAsync(PendingSave);
  }

  // Waits for the save before, then writes the value current by then, unless it was written already.
  private async Task SaveAfterAsync(Task previous)
  {
    await previous;
    LocalPreferences value = Current;
    if (value == _written)
    {
      return;
    }

    _written = value;

    // Never cancelled by the UI: a lost change would surprise the person on the next start.
    await _store.SaveAsync(value, CancellationToken.None);
  }
}