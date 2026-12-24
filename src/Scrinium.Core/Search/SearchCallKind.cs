namespace Scrinium.Core.Search;

/// <summary>What a measured search call was for (ADMIN-4).</summary>
public enum SearchCallKind
{
  /// <summary>A page of search results.</summary>
  Search,

  /// <summary>"Documents like this one".</summary>
  Similar,

  /// <summary>The filter panel's counts.</summary>
  Facets,
}