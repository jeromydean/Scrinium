using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class VocabularyTests
{
  [Fact]
  public void WordFor_FirstWords_AreFourLettersInOrder()
  {
    Assert.Equal("bbbb", Vocabulary.WordFor(0));
    Assert.Equal("bbbc", Vocabulary.WordFor(1));
  }

  [Fact]
  public void Words_AreDistinctAndUseNoVowelsSOrY()
  {
    Vocabulary vocabulary = new(5000, 1.0);

    Assert.Equal(5000, vocabulary.Words.Distinct().Count());
    Assert.All(vocabulary.Words, w => Assert.DoesNotContain(w, c => "aeiousy".Contains(c, StringComparison.Ordinal)));
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(DataShape.MaxVocabularySize)]
  public void WordFor_OutOfRange_Throws(int index)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Vocabulary.WordFor(index));
  }

  [Fact]
  public void SampleRank_FavorsCommonWords()
  {
    Vocabulary vocabulary = new(1000, 1.0);
    Random random = new(1);

    int[] counts = new int[1000];
    for (int i = 0; i < 100_000; i++)
    {
      counts[vocabulary.SampleRank(random)]++;
    }

    Assert.True(counts[0] > counts[9] * 5);
    Assert.InRange(counts[0] / 100_000.0, vocabulary.Probability(0) * 0.9, vocabulary.Probability(0) * 1.1);
  }

  [Fact]
  public void RankNearestSheetShare_ReturnsARankNearTheTarget()
  {
    Vocabulary vocabulary = new(50_000, 1.0);

    int rank = vocabulary.RankNearestSheetShare(0.001, 150);

    Assert.InRange(vocabulary.ExpectedSheetShare(rank, 150), 0.0009, 0.0011);
  }
}