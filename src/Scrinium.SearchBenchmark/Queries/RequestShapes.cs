namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Names of the <see cref="RequestShape"/> values for the report.</summary>
public static class RequestShapes
{
  /// <summary>Matching pages asked for per hit, as the API's default <c>pages</c>.</summary>
  public const int MatchingPagesPerHit = 20;

  /// <summary>Every shape, in report order.</summary>
  public static IReadOnlyList<RequestShape> All { get; } = [RequestShape.Before, RequestShape.MatchingPages, RequestShape.ExactSheetCount, RequestShape.Production];

  /// <summary>The query kinds the shapes are compared on: a blank query, a common word and a rare word.</summary>
  public static IReadOnlyList<QueryKind> Kinds { get; } = [QueryKind.All, QueryKind.CommonWord, QueryKind.RareWord];

  /// <summary>Whether the shape lists each bundle's matching pages (<c>inner_hits</c>).</summary>
  public static bool HasMatchingPages(this RequestShape shape) => shape is RequestShape.MatchingPages or RequestShape.Production;

  /// <summary>A short label.</summary>
  public static string Label(this RequestShape shape) => shape switch
  {
    RequestShape.Before => "Before (no pages, no sheet count)",
    RequestShape.MatchingPages => "inner_hits, pages=" + MatchingPagesPerHit,
    RequestShape.ExactSheetCount => "track_total_hits: true",
    RequestShape.Production => "Production (both)",
    _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown request shape."),
  };
}