using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Queries;

/// <summary>
/// The words the word queries rotate through. Each request takes the next word, so a repeated request
/// from one user misses the query result cache and measures the filter cache alone.
/// </summary>
public sealed class QueryWords
{
  /// <summary>How many words each list holds.</summary>
  public const int Rotation = 20;

  /// <summary>The target sheet share of a rare word.</summary>
  public const double RareSheetShare = 1.0 / 10_000;

  private QueryWords(IReadOnlyList<int> common, IReadOnlyList<int> rare, IReadOnlyList<int> second, Vocabulary vocabulary, int wordsPerPage)
  {
    CommonRanks = common;
    RareRanks = rare;
    SecondRanks = second;
    _vocabulary = vocabulary;
    _wordsPerPage = wordsPerPage;
  }

  private readonly Vocabulary _vocabulary;
  private readonly int _wordsPerPage;

  /// <summary>The ranks of the common words: from rank 0.5% of the vocabulary on, so within its top 1%.</summary>
  public IReadOnlyList<int> CommonRanks { get; }

  /// <summary>The ranks of the rare words, around the rank nearest <see cref="RareSheetShare"/>.</summary>
  public IReadOnlyList<int> RareRanks { get; }

  /// <summary>The ranks of the second word of the AND query: from rank 2% of the vocabulary on.</summary>
  public IReadOnlyList<int> SecondRanks { get; }

  /// <summary>Picks the words for <paramref name="world"/>.</summary>
  public static QueryWords For(BenchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    Vocabulary vocabulary = world.Vocabulary;
    int size = vocabulary.Words.Count;
    int perPage = world.Shape.WordsPerPage;
    int rotation = Math.Min(Rotation, size / 10);

    int commonStart = size / 200;
    int secondStart = size / 50;
    int rareCenter = vocabulary.RankNearestSheetShare(RareSheetShare, perPage);
    int rareStart = Math.Clamp(rareCenter - (rotation / 2), 0, size - rotation);

    return new QueryWords(
      Enumerable.Range(commonStart, rotation).ToList(),
      Enumerable.Range(rareStart, rotation).ToList(),
      Enumerable.Range(secondStart, rotation).ToList(),
      vocabulary,
      perPage);
  }

  /// <summary>The user query of request number <paramref name="request"/> of <paramref name="kind"/>; blank for the empty searches.</summary>
  public string QueryFor(QueryKind kind, int request)
  {
    int slot = ((request % CommonRanks.Count) + CommonRanks.Count) % CommonRanks.Count;
    return kind switch
    {
      QueryKind.All or QueryKind.Facet or QueryKind.FacetFiltered => string.Empty,
      QueryKind.CommonWord => _vocabulary.Words[CommonRanks[slot]],
      QueryKind.RareWord => _vocabulary.Words[RareRanks[slot]],
      QueryKind.TwoWords => _vocabulary.Words[CommonRanks[slot]] + " " + _vocabulary.Words[SecondRanks[slot]],
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown query kind."),
    };
  }

  /// <summary>The mean expected sheet share of a word list.</summary>
  public double MeanSheetShare(IReadOnlyList<int> ranks)
  {
    ArgumentNullException.ThrowIfNull(ranks);
    return ranks.Count == 0 ? 0 : ranks.Average(r => _vocabulary.ExpectedSheetShare(r, _wordsPerPage));
  }
}