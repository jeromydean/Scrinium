using Scrinium.Client.Api;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Load;

/// <summary>
/// What the simulated users search for (ADMIN-4): the sample set's own words, so the searches find documents. The same
/// seed gives the same sequence. Not safe for use from several threads.
/// </summary>
public sealed class SearchQueryMix
{
  private const int ShortestWord = 4;

  private const double NextPageShare = 0.25;

  private const double SimilarShare = 0.05;

  private readonly Random _random;

  /// <summary>Creates the mix.</summary>
  /// <param name="seed">The seed of the sequence.</param>
  public SearchQueryMix(int seed)
  {
    _random = new Random(seed);
  }

  /// <summary>
  /// The words searched for: those of the sample set's topics, services and drugs, without numbers, units and other
  /// short words nobody would search for alone.
  /// </summary>
  public static IReadOnlyList<string> Words { get; } =
  [
    .. SampleVocabulary.Topics.Concat(SampleVocabulary.Services).Concat(SampleVocabulary.Drugs)
      .SelectMany(p => p.Split(' '))
      .Where(w => w.Length >= ShortestWord && w.All(char.IsAsciiLetter))
      .Distinct(StringComparer.OrdinalIgnoreCase),
  ];

  /// <summary>The sample set's planted searches.</summary>
  public static IReadOnlyList<string> ExpectedQueries { get; } = [.. SampleCore.ExpectedSearches(SampleCore.Size).Select(s => s.Query)];

  /// <summary>The next user's search: 50% a word, 20% a planted search, 15% two words, 10% the marker, 5% no text.</summary>
  public SearchAction Next()
  {
    SearchActionKind kind = _random.Next(100) switch
    {
      < 50 => SearchActionKind.Word,
      < 70 => SearchActionKind.Expected,
      < 85 => SearchActionKind.TwoWords,
      < 95 => SearchActionKind.Marker,
      _ => SearchActionKind.Browse,
    };
    string query = kind switch
    {
      SearchActionKind.Word => Pick(Words),
      SearchActionKind.Expected => Pick(ExpectedQueries),
      SearchActionKind.TwoWords => Pick(Words) + " " + Pick(Words),
      SearchActionKind.Marker => SampleVocabulary.Marker,
      _ => string.Empty,
    };
    return new SearchAction(
      kind,
      query,
      kind == SearchActionKind.Browse ? SearchSort.UploadedNewest : SearchSort.Relevance,
      _random.NextDouble() < NextPageShare,
      _random.NextDouble() < SimilarShare);
  }

  private string Pick(IReadOnlyList<string> values) => values[_random.Next(values.Count)];
}