namespace Scrinium.Desktop.Views;

/// <summary>What a key of the whole app does (UI-31).</summary>
public enum ShellAction
{
  /// <summary>The key is not one of the app's.</summary>
  None,

  /// <summary>Show Home.</summary>
  Home,

  /// <summary>Show the search.</summary>
  Search,

  /// <summary>Show the last active document.</summary>
  OpenDocuments,

  /// <summary>Show the Processing screen.</summary>
  Processing,

  /// <summary>Show Admin.</summary>
  Admin,

  /// <summary>Show Preferences.</summary>
  Preferences,

  /// <summary>Choose files to upload.</summary>
  Upload,

  /// <summary>Show the keyboard shortcuts.</summary>
  Shortcuts,

  /// <summary>Open or close the filters.</summary>
  Filters,

  /// <summary>Show the results as a list.</summary>
  ListView,

  /// <summary>Show the results as a table.</summary>
  TableView,

  /// <summary>Show the results as a grid.</summary>
  GridView,

  /// <summary>Clear all filters.</summary>
  ClearFilters,
}