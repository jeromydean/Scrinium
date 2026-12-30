namespace Scrinium.Client.ViewModels;

/// <summary>What a <see cref="FilterLink"/> does to its filter (SEARCH-23).</summary>
public enum FilterLinkAction
{
  /// <summary>Adds the value to the picked ones (a plain click).</summary>
  Add,

  /// <summary>Makes the value the filter's only one; other filters stay.</summary>
  Only,

  /// <summary>Leaves the value out.</summary>
  LeaveOut,
}