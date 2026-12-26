using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Queries;

/// <summary>One search text of the bundles suite, with its words told apart.</summary>
/// <param name="Required">The words every result must have; none for a blank search.</param>
/// <param name="Excluded">The words no result may have.</param>
/// <param name="IsPhrase">Whether the required words are one quoted phrase.</param>
public sealed record BundleQuery(IReadOnlyList<string> Required, IReadOnlyList<string> Excluded, bool IsPhrase)
{
  /// <summary>The blank search.</summary>
  public static readonly BundleQuery Blank = new([], [], false);

  /// <summary>Whether there is nothing to search for.</summary>
  public bool IsBlank => Required.Count == 0;

  /// <summary>The text as typed in the search box.</summary>
  public string Text => string.Join(' ', Excluded.Select(w => "-" + w).Prepend(PageText)).Trim();

  /// <summary>The text of the second request, which looks for pages: without the excluded words.</summary>
  public string PageText => IsPhrase ? "\"" + string.Join(' ', Required) + "\"" : string.Join(' ', Required);

  /// <summary>The query of request number <paramref name="request"/> of <paramref name="kind"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="words"/> is null.</exception>
  public static BundleQuery For(BundleQueryKind kind, int request, QueryWords words)
  {
    ArgumentNullException.ThrowIfNull(words);
    int pair = request % PlantedPairs.Count;
    return kind switch
    {
      BundleQueryKind.Blank or BundleQueryKind.Facets or BundleQueryKind.FacetsFiltered => Blank,
      BundleQueryKind.CommonWord => Words(words.QueryFor(QueryKind.CommonWord, request)),
      BundleQueryKind.RareWord => Words(words.QueryFor(QueryKind.RareWord, request)),
      BundleQueryKind.TwoWords or BundleQueryKind.FacetsTwoWords => Words(words.QueryFor(QueryKind.TwoWords, request)),
      BundleQueryKind.PlantedPair => new([PlantedPairs.FirstWord(pair), PlantedPairs.SecondWord(pair)], [], false),
      BundleQueryKind.PlantedPhrase => new([PlantedPairs.FirstWord(pair), PlantedPairs.SecondWord(pair)], [], true),
      BundleQueryKind.PlantedExcluded => new([PlantedPairs.FirstWord(pair)], [PlantedPairs.SecondWord(pair)], false),
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown query kind."),
    };
  }

  private static BundleQuery Words(string text) => new(text.Split(' '), [], false);
}