namespace Scrinium.Client.ViewModels;

/// <summary>How the search results are shown (UI-30). The choice is kept on the machine (<see cref="Preferences.LocalPreferences"/>).</summary>
public enum ResultView
{
  /// <summary>Rows with a thumbnail, the facts line, a snippet and the matching pages.</summary>
  List,

  /// <summary>One line per result in columns; a click on a column header sorts by it.</summary>
  Table,

  /// <summary>Tiles with a large thumbnail.</summary>
  Grid,
}