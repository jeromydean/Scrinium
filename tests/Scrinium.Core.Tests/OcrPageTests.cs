using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public sealed class OcrPageTests
{
  [Fact]
  public void Text_WordsAndLines_JoinsWordsBySpacesAndLinesByNewlines()
  {
    OcrPage page = new(100, 100, [Line("Invoice", "4711"), Line("Total:", "12,50", "EUR")]);

    Assert.Equal("Invoice 4711\nTotal: 12,50 EUR", page.Text);
  }

  [Fact]
  public void Text_WhiteSpaceAndControlCharactersInWords_BecomeOneSpace()
  {
    OcrPage page = new(100, 100, [Line("a\u0000b", "c\t\td", " e ")]);

    Assert.Equal("a b c d e", page.Text);
  }

  [Fact]
  public void Text_LineOfOnlyWhiteSpace_IsDropped()
  {
    OcrPage page = new(100, 100, [Line("one"), Line(" ", "\u0001"), Line("two")]);

    Assert.Equal("one\ntwo", page.Text);
  }

  [Fact]
  public void Text_NoLines_IsEmpty()
  {
    Assert.Equal(string.Empty, OcrPage.Empty.Text);
    Assert.Equal((0, 0), (OcrPage.Empty.Width, OcrPage.Empty.Height));
  }

  private static OcrLine Line(params string[] words) =>
    new(new OcrBox(0, 0, 10, 10), 0, 0, 10, 0, words.Select(w => new OcrWord(w, new OcrBox(0, 0, 1, 1), 90)).ToList());
}