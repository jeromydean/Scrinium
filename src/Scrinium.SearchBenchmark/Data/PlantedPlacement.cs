namespace Scrinium.SearchBenchmark.Data;

/// <summary>Where a bundle holds the two words of its planted pair.</summary>
public enum PlantedPlacement
{
  /// <summary>Next to each other on one page, so the quoted phrase matches too.</summary>
  SamePage,

  /// <summary>The first word ends a page and the second starts the next: together, but not a phrase.</summary>
  AcrossPageBreak,

  /// <summary>The first word starts the bundle and the second ends it.</summary>
  FarApart,

  /// <summary>Only the first word is there.</summary>
  FirstWordOnly,
}