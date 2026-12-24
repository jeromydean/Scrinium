using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Preferences;

/// <summary>
/// The desktop app's choices kept on this machine (UI-30), in <see cref="ScriniumClientOptions.PreferencesFilePath"/>.
/// Nothing here is a secret. Choices that follow a person between machines belong on the server (PREF-1).
/// </summary>
/// <param name="View">How the search results are shown.</param>
public sealed record LocalPreferences(ResultView View = ResultView.List)
{
  /// <summary>The choices of a first start: the list view.</summary>
  public static LocalPreferences Default { get; } = new();
}