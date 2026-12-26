namespace Scrinium.SearchBenchmark.Queries;

/// <summary>Names and groups of the <see cref="BundleQueryKind"/> values.</summary>
public static class BundleQueryKinds
{
  /// <summary>Every kind, in report order.</summary>
  public static IReadOnlyList<BundleQueryKind> All { get; } = Enum.GetValues<BundleQueryKind>();

  /// <summary>Whether the kind asks for facets rather than results.</summary>
  public static bool IsFacets(this BundleQueryKind kind) =>
    kind is BundleQueryKind.Facets or BundleQueryKind.FacetsFiltered or BundleQueryKind.FacetsTwoWords;

  /// <summary>A short label.</summary>
  public static string Label(this BundleQueryKind kind) => kind switch
  {
    BundleQueryKind.Blank => "Blank search",
    BundleQueryKind.CommonWord => "Common word",
    BundleQueryKind.RareWord => "Rare word",
    BundleQueryKind.TwoWords => "Two common words",
    BundleQueryKind.PlantedPair => "Planted pair",
    BundleQueryKind.PlantedPhrase => "Planted pair, quoted",
    BundleQueryKind.PlantedExcluded => "Planted `first -second`",
    BundleQueryKind.Facets => "Facets, blank search",
    BundleQueryKind.FacetsFiltered => "Facets, type, tag and 30 days",
    BundleQueryKind.FacetsTwoWords => "Facets, two common words",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown query kind."),
  };
}