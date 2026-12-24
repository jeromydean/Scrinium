using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public sealed class OcrReadQualityTests
{
  [Fact]
  public void NeedsStraightening_FullConfidentUprightPage_IsFalse()
  {
    Assert.False(OcrReadQuality.NeedsStraightening(Page(words: 20, confidence: 95)));
  }

  [Fact]
  public void NeedsStraightening_UnreadableOrEmptyPage_IsTrue()
  {
    Assert.True(OcrReadQuality.NeedsStraightening(null));
    Assert.True(OcrReadQuality.NeedsStraightening(OcrPage.Empty));
  }

  [Theory]
  [InlineData(10, false)]
  [InlineData(9, true)]
  public void NeedsStraightening_FewLetters_IsTrueBelowTheLimit(int words, bool expected)
  {
    // Each word has 10 letters; the limit is 100.
    Assert.Equal(expected, OcrReadQuality.NeedsStraightening(Page(words, confidence: 95)));
  }

  [Theory]
  [InlineData(80, false)]
  [InlineData(79, true)]
  public void NeedsStraightening_LowMeanConfidence_IsTrueBelowTheLimit(int confidence, bool expected)
  {
    Assert.Equal(expected, OcrReadQuality.NeedsStraightening(Page(words: 20, confidence)));
  }

  [Theory]
  [InlineData(1.9, false)]
  [InlineData(2.1, true)]
  [InlineData(-2.1, true)]
  public void NeedsStraightening_TiltedLines_IsTrueFromTheLimit(double degrees, bool expected)
  {
    Assert.Equal(expected, OcrReadQuality.NeedsStraightening(Page(words: 20, confidence: 95, slope: Math.Tan(degrees * Math.PI / 180))));
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(180, false)]
  [InlineData(90, true)]
  [InlineData(270, true)]
  public void NeedsStraightening_PageOnItsSide_IsTrueBecauseItsTiltIsUnknown(int textAngle, bool expected)
  {
    Assert.Equal(expected, OcrReadQuality.NeedsStraightening(Page(words: 20, confidence: 95, textAngle: textAngle)));
  }

  [Fact]
  public void NeedsStraightening_OneTiltedLineAmongStraightOnes_IsFalse()
  {
    OcrPage straight = Page(words: 20, confidence: 95);
    OcrPage tilted = Page(words: 5, confidence: 95, slope: 0.3);

    Assert.False(OcrReadQuality.NeedsStraightening(new OcrPage(1000, 1000, [.. straight.Lines, .. tilted.Lines])));
  }

  [Theory]
  [InlineData(16, true)]
  [InlineData(15, false)]
  public void PrefersStraightened_FewerLetters_IsTrueWithAtLeastFourFifths(int words, bool expected)
  {
    Assert.Equal(expected, OcrReadQuality.PrefersStraightened(Page(words: 20, confidence: 90), Page(words, confidence: 90)));
  }

  [Fact]
  public void PrefersStraightened_FirstReadIsLowConfidenceNoise_CountsOnlyConfidentWords()
  {
    Assert.True(OcrReadQuality.PrefersStraightened(Page(words: 40, confidence: 59), Page(words: 2, confidence: 90)));
  }

  [Fact]
  public void PrefersStraightened_FirstReadFailed_IsTrueOnlyWhenTheSecondHasText()
  {
    Assert.True(OcrReadQuality.PrefersStraightened(null, Page(words: 1, confidence: 90)));
    Assert.False(OcrReadQuality.PrefersStraightened(null, OcrPage.Empty));
  }

  [Fact]
  public void PrefersStraightened_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => OcrReadQuality.PrefersStraightened(OcrPage.Empty, null!)); // null! tests the guard.
  }

  private static OcrPage Page(int words, int confidence, double slope = 0, int textAngle = 0)
  {
    OcrBox box = new(0, 0, 100, 20);
    List<OcrWord> read = Enumerable.Range(0, words).Select(_ => new OcrWord("abcdefgh12", box, confidence)).ToList();
    return new OcrPage(1000, 1000, [new OcrLine(box, slope, 0, 20, textAngle, read)]);
  }
}