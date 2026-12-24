namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>Facts about <see cref="SearchFilterKey"/> values.</summary>
internal static class SearchFilterKeys
{
  /// <summary>
  /// Whether a clause of this key matches every sheet of a bundle or none (document type, tags, routed tags, document
  /// numbers), so it never splits a bundle and its facet can count the bundle's anchor sheet (POC-6 slice 4).
  /// </summary>
  public static bool IsBundleLevel(this SearchFilterKey key) => key is SearchFilterKey.DocumentType
    or SearchFilterKey.Tags
    or SearchFilterKey.RoutedToMe
    or SearchFilterKey.DocumentNumber;
}