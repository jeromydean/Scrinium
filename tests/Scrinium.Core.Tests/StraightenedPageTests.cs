using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public sealed class StraightenedPageTests
{
  // The copy is 400 × 200 pixels larger than the page, so 200 and 100 pixels of margin come off.
  private static readonly StraightenedPage Copy = new([1], 20.6, 1400, 1200, 1000, 1000);

  [Fact]
  public void PlaceOnPage_SameResolution_TakesTheMarginsOffAndKeepsTheSkew()
  {
    OcrPage page = Copy.PlaceOnPage(Read(1400, 1200, 1));

    Assert.Equal((1000, 1000, 20.6), (page.Width, page.Height, page.SkewDegrees));
    OcrLine line = Assert.Single(page.Lines);
    Assert.Equal(new OcrBox(100, 200, 500, 240), line.Box);
    Assert.Equal((0.01, -7.0, 38.0, 90), (line.BaselineSlope, line.BaselineOffset, line.XSize, line.TextAngle));
    Assert.Equal(new OcrWord("Word", new OcrBox(-190, 200, 300, 233), 96), Assert.Single(line.Words));
  }

  [Fact]
  public void PlaceOnPage_OcrRenderedAtTwiceTheSize_ScalesBack()
  {
    OcrPage expected = Copy.PlaceOnPage(Read(1400, 1200, 1));

    OcrPage page = Copy.PlaceOnPage(Read(2800, 2400, 2));

    Assert.Equal(expected.Lines[0] with { Words = [] }, page.Lines[0] with { Words = [] });
    Assert.Equal(expected.Lines[0].Words, page.Lines[0].Words);
  }

  [Fact]
  public void PlaceOnPage_NothingRead_IsEmpty()
  {
    Assert.Same(OcrPage.Empty, Copy.PlaceOnPage(OcrPage.Empty));
  }

  [Fact]
  public void PlaceOnPage_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => Copy.PlaceOnPage(null!)); // null! tests the guard.
  }

  private static OcrPage Read(int width, int height, int scale) =>
    new(width, height, [new OcrLine(
      new OcrBox(300 * scale, 300 * scale, 700 * scale, 340 * scale),
      0.01,
      -7 * scale,
      38 * scale,
      90,
      [new OcrWord("Word", new OcrBox(10 * scale, 300 * scale, 500 * scale, 333 * scale), 96)])]);
}