namespace Scrinium.Client.ViewModels;

/// <summary>What a filter option does (SEARCH-23); it is never two things at once.</summary>
public enum FilterOptionState
{
  /// <summary>Nothing.</summary>
  Off,

  /// <summary>Documents with the value are found.</summary>
  Picked,

  /// <summary>Documents with the value are left out.</summary>
  LeftOut,
}