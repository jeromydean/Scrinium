using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Preferences;

/// <summary>
/// The person's preferences and the pinned panels (PREF-1, UI-38), all kept on this machine in
/// <see cref="ScriniumClientOptions.PreferencesFilePath"/>, one file per OS account. Nothing here is a secret or
/// personal data. <see cref="LocalPreferencesService"/> owns the current value.
/// </summary>
/// <param name="View">How the search results are shown.</param>
/// <param name="Theme">Match system, Light or Dark.</param>
/// <param name="DefaultSortField">What the search is sorted by when the app starts and after signing in.</param>
/// <param name="DefaultSortDescending">The default sort's direction; always <c>false</c> for relevance.</param>
/// <param name="DefaultZoom">The zoom documents opened next start at.</param>
/// <param name="InspectorPinned">Whether documents' Details panel (the inspector) is pinned.</param>
/// <param name="PageStripPinned">Whether documents' Pages panel (the page strip) is pinned.</param>
public sealed record LocalPreferences(
  ResultView View = ResultView.List,
  ThemePreference Theme = ThemePreference.System,
  SearchSortField DefaultSortField = SearchSortField.Relevance,
  bool DefaultSortDescending = false,
  ViewerZoom DefaultZoom = ViewerZoom.FitWidth,
  bool InspectorPinned = false,
  bool PageStripPinned = true)
{
  /// <summary>The widths the person gave the results table's columns (UI-47).</summary>
  public ResultTableColumnWidths TableColumns { get; init; } = ResultTableColumnWidths.Default;

  /// <summary>The preferences of a first start.</summary>
  public static LocalPreferences Default { get; } = new();

  /// <summary>Returns a copy whose relevance sort has no direction (<see cref="DefaultSortDescending"/> is <c>false</c>).</summary>
  public LocalPreferences Normalized() =>
    DefaultSortField == SearchSortField.Relevance && DefaultSortDescending ? this with { DefaultSortDescending = false } : this;
}