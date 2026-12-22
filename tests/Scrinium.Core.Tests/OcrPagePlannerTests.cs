using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class OcrPagePlannerTests
{
  private const int Threshold = 20;

  private static readonly Identity FileId = Identity.FromGuid(Guid.Parse("0197a1b2-0000-7000-8000-000000000001"));
  private static readonly Identity OtherFileId = Identity.FromGuid(Guid.Parse("0197a1b2-0000-7000-8000-000000000002"));

  // Exactly 20 letters and digits, with spaces and punctuation that don't count.
  private const string TwentyChars = "Invoice 2026, no. 1234567!";

  [Fact]
  public void PagesToRecognize_NoRows_ReturnsEveryPage()
  {
    Assert.Equal([0, 1, 2], OcrPagePlanner.PagesToRecognize(3, [], Threshold));
  }

  [Fact]
  public void PagesToRecognize_PageCountZero_ReturnsNothing()
  {
    Assert.Empty(OcrPagePlanner.PagesToRecognize(0, [], Threshold));
  }

  [Theory]
  [InlineData("", true)]
  [InlineData("Page 1", true)]
  [InlineData("Invoice 2026, no. 123456", true)]
  [InlineData(TwentyChars, false)]
  [InlineData(TwentyChars + " more words", false)]
  public void PagesToRecognize_TextLayerRow_IsReturnedOnlyBelowTheThreshold(string text, bool expected)
  {
    IReadOnlyList<int> pages = OcrPagePlanner.PagesToRecognize(1, [TextLayer(0, text)], Threshold);

    Assert.Equal(expected, pages.Contains(0));
  }

  [Theory]
  [InlineData("")]
  [InlineData("x")]
  public void PagesToRecognize_OcrRow_IsNeverReturned(string text)
  {
    IReadOnlyList<int> pages = OcrPagePlanner.PagesToRecognize(2, [Ocr(0, text)], Threshold);

    Assert.Equal([1], pages);
  }

  [Fact]
  public void PagesToRecognize_MixedRows_ReturnsTheMissingAndSparsePagesInOrder()
  {
    PageText[] stored = [Ocr(3, "done"), TextLayer(0, TwentyChars), TextLayer(2, "Page 3")];

    Assert.Equal([1, 2, 4], OcrPagePlanner.PagesToRecognize(5, stored, Threshold));
  }

  [Fact]
  public void PagesToRecognize_RowPastThePageCount_IsIgnored()
  {
    Assert.Equal([0], OcrPagePlanner.PagesToRecognize(1, [TextLayer(5, TwentyChars)], Threshold));
  }

  [Fact]
  public void PagesToRecognize_ThresholdZero_KeepsEveryTextLayer()
  {
    Assert.Equal([1], OcrPagePlanner.PagesToRecognize(2, [TextLayer(0, string.Empty)], 0));
  }

  [Fact]
  public void PagesToRecognize_NegativePageCount_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OcrPagePlanner.PagesToRecognize(-1, [], Threshold));
  }

  [Fact]
  public void PagesToRecognize_NegativeThreshold_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OcrPagePlanner.PagesToRecognize(1, [], -1));
  }

  [Fact]
  public void PagesToRecognize_NullRows_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => OcrPagePlanner.PagesToRecognize(1, null!, Threshold)); // null! tests the guard.
  }

  [Fact]
  public void Choose_NoTextLayer_ReturnsTheOcrText()
  {
    PageText chosen = OcrPagePlanner.Choose(FileId, 2, null, "Scanned words");

    Assert.Equal((FileId, 2, "Scanned words", PageTextSource.Ocr), (chosen.SourceFileId, chosen.SourceIndex, chosen.Text, chosen.Source));
  }

  [Fact]
  public void Choose_NoTextLayerAndEmptyOcr_ReturnsAnEmptyOcrText()
  {
    PageText chosen = OcrPagePlanner.Choose(FileId, 0, null, string.Empty);

    Assert.Equal((string.Empty, PageTextSource.Ocr), (chosen.Text, chosen.Source));
  }

  [Fact]
  public void Choose_OcrHasMoreLettersAndDigits_ReturnsTheOcrText()
  {
    PageText chosen = OcrPagePlanner.Choose(FileId, 0, TextLayer(0, "Page 1"), "Page 1 Dear customer");

    Assert.Equal(("Page 1 Dear customer", PageTextSource.Ocr), (chosen.Text, chosen.Source));
  }

  [Fact]
  public void Choose_TextLayerHasMore_KeepsTheTextLayer()
  {
    PageText layer = TextLayer(0, "Total 42 EUR");

    PageText chosen = OcrPagePlanner.Choose(FileId, 0, layer, "T0ta1");

    Assert.Same(layer, chosen);
  }

  [Fact]
  public void Choose_Tie_KeepsTheTextLayer()
  {
    PageText layer = TextLayer(0, "abc 12");

    PageText chosen = OcrPagePlanner.Choose(FileId, 0, layer, "a.b.c-1-2 !!");

    Assert.Same(layer, chosen);
  }

  [Theory]
  [InlineData(false, 0, false)]
  [InlineData(true, 1, false)]
  [InlineData(true, 0, true)]
  public void Choose_TextLayerOfAnotherPageOrFromOcr_ThrowsArgumentException(bool sameFile, int index, bool fromOcr)
  {
    Identity file = sameFile ? FileId : OtherFileId;
    PageText layer = PageText.Create(file, index, "text", fromOcr ? PageTextSource.Ocr : PageTextSource.TextLayer);

    Assert.Throws<ArgumentException>(() => OcrPagePlanner.Choose(FileId, 0, layer, "ocr"));
  }

  [Fact]
  public void Choose_NullOcrText_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => OcrPagePlanner.Choose(FileId, 0, null, null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData("", 0)]
  [InlineData("  .,;!? \n\t", 0)]
  [InlineData("Page 1", 5)]
  [InlineData("Grüße, Straße 12", 13)]
  [InlineData(TwentyChars, 20)]
  public void CountLettersAndDigits_Text_CountsOnlyLettersAndDigits(string text, int expected)
  {
    Assert.Equal(expected, OcrPagePlanner.CountLettersAndDigits(text));
  }

  private static PageText TextLayer(int index, string text) => PageText.Create(FileId, index, text, PageTextSource.TextLayer);

  private static PageText Ocr(int index, string text) => PageText.Create(FileId, index, text, PageTextSource.Ocr);
}