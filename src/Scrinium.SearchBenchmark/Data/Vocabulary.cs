using System.Text;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// The synthetic words of the page text, ranked by a Zipf distribution: word 0 is the most common.
/// Words use consonants only, without <c>s</c> and <c>y</c>, so the English stemmer and stop words of
/// <c>text_en</c> leave every word whole and distinct.
/// </summary>
public sealed class Vocabulary
{
  /// <summary>The letters words are spelled with.</summary>
  public const string Letters = "bcdfghjklmnpqrtvwxz";

  private const int WordLength = 4;

  private readonly string[] _words;
  private readonly double[] _cumulative;
  private readonly double[] _probability;

  /// <summary>Creates a vocabulary of <paramref name="size"/> words with Zipf exponent <paramref name="exponent"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException">The size is outside 1..<see cref="DataShape.MaxVocabularySize"/>, or the exponent isn't positive.</exception>
  public Vocabulary(int size, double exponent)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(size, DataShape.MaxVocabularySize);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exponent);

    _words = new string[size];
    _probability = new double[size];
    _cumulative = new double[size];
    double total = 0;
    for (int i = 0; i < size; i++)
    {
      _words[i] = WordFor(i);
      _probability[i] = 1.0 / Math.Pow(i + 1, exponent);
      total += _probability[i];
    }

    double running = 0;
    for (int i = 0; i < size; i++)
    {
      _probability[i] /= total;
      running += _probability[i];
      _cumulative[i] = running;
    }

    _cumulative[size - 1] = 1.0;
  }

  /// <summary>The words, most common first.</summary>
  public IReadOnlyList<string> Words => _words;

  /// <summary>Spells word number <paramref name="index"/>: four letters of <see cref="Letters"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException">The index is negative or too large to spell.</exception>
  public static string WordFor(int index)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(index);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, DataShape.MaxVocabularySize);

    StringBuilder word = new(WordLength);
    int rest = index;
    for (int i = 0; i < WordLength; i++)
    {
      word.Insert(0, Letters[rest % Letters.Length]);
      rest /= Letters.Length;
    }

    return word.ToString();
  }

  /// <summary>Draws a word's rank.</summary>
  public int SampleRank(Random random)
  {
    ArgumentNullException.ThrowIfNull(random);
    int found = Array.BinarySearch(_cumulative, random.NextDouble());
    int rank = found >= 0 ? found : ~found;
    return Math.Min(rank, _words.Length - 1);
  }

  /// <summary>The chance that one drawn word is the word at <paramref name="rank"/>.</summary>
  public double Probability(int rank) => _probability[rank];

  /// <summary>The expected share of sheets of <paramref name="wordsPerPage"/> words that contain the word at <paramref name="rank"/>.</summary>
  public double ExpectedSheetShare(int rank, int wordsPerPage) => 1 - Math.Pow(1 - _probability[rank], wordsPerPage);

  /// <summary>The rank whose expected sheet share is nearest to <paramref name="share"/>.</summary>
  public int RankNearestSheetShare(double share, int wordsPerPage)
  {
    int best = 0;
    double bestDistance = double.MaxValue;
    for (int rank = 0; rank < _words.Length; rank++)
    {
      double distance = Math.Abs(Math.Log(ExpectedSheetShare(rank, wordsPerPage)) - Math.Log(share));
      if (distance < bestDistance)
      {
        best = rank;
        bestDistance = distance;
      }
    }

    return best;
  }
}