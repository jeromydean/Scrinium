namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Names of the <see cref="QueryKind"/> values for the report.</summary>
public static class QueryKinds
{
  /// <summary>Every kind, in report order.</summary>
  public static IReadOnlyList<QueryKind> All { get; } = [QueryKind.All, QueryKind.CommonWord, QueryKind.RareWord, QueryKind.TwoWords, QueryKind.Facet, QueryKind.FacetFiltered];

  /// <summary>
  /// Whether the kind's count is every visible bundle, so it can be checked against the generator. For
  /// <see cref="QueryKind.Facet"/> the count is the sum of the document type counts, "No type" included.
  /// </summary>
  public static bool MatchesEverything(this QueryKind kind) => kind is QueryKind.All or QueryKind.Facet;

  /// <summary>Whether the kind sends the facets request rather than a search.</summary>
  public static bool IsFacets(this QueryKind kind) => kind is QueryKind.Facet or QueryKind.FacetFiltered;

  /// <summary>A short label.</summary>
  public static string Label(this QueryKind kind) => kind switch
  {
    QueryKind.All => "Empty search (q=*:*)",
    QueryKind.CommonWord => "Common word",
    QueryKind.RareWord => "Rare word",
    QueryKind.TwoWords => "Two words (AND)",
    QueryKind.Facet => "Empty search with facet",
    QueryKind.FacetFiltered => "Facets with type, tag and 30 days",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown query kind."),
  };
}