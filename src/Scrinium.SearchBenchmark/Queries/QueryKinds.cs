namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Names of the <see cref="QueryKind"/> values for the report.</summary>
public static class QueryKinds
{
  /// <summary>Every kind, in report order.</summary>
  public static IReadOnlyList<QueryKind> All { get; } = [QueryKind.All, QueryKind.CommonWord, QueryKind.RareWord, QueryKind.TwoWords, QueryKind.Facet];

  /// <summary>Whether the kind matches every visible bundle, so its hit count can be checked against the generator.</summary>
  public static bool MatchesEverything(this QueryKind kind) => kind is QueryKind.All or QueryKind.Facet;

  /// <summary>A short label.</summary>
  public static string Label(this QueryKind kind) => kind switch
  {
    QueryKind.All => "Empty search (q=*:*)",
    QueryKind.CommonWord => "Common word",
    QueryKind.RareWord => "Rare word",
    QueryKind.TwoWords => "Two words (AND)",
    QueryKind.Facet => "Empty search with facet",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown query kind."),
  };
}