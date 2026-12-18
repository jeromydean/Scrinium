using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

public class SyntheticPdfTests
{
  [Fact]
  public void CreatePage_Lines_WritesAValidSinglePageA4Pdf()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreatePage(["Invoice.pdf", "Page 1 of 2"]));

    Assert.Contains("/Type /Pages /Kids [3 0 R] /Count 1", text, StringComparison.Ordinal);
    Assert.Contains("/MediaBox [0 0 595 842]", text, StringComparison.Ordinal);
    Assert.Contains("/BaseFont /Helvetica", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreatePage_Lines_DrawsEachLineInOrder()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreatePage(["first", "second", "third"]));

    Assert.Equal(["first", "second", "third"], PdfStructure.ShownStrings(text));
  }

  [Fact]
  public void CreatePage_SpecialCharacters_AreEscapedAndOffsetsStillHold()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreatePage([@"a(b)c\d ü € end"]));

    Assert.Equal([@"a\(b\)c\\d ? ? end"], PdfStructure.ShownStrings(text));
  }

  [Fact]
  public void CreatePage_NoLines_IsStillAValidPage()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreatePage([]));

    Assert.Empty(PdfStructure.ShownStrings(text));
    Assert.Contains("/Count 1", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("plain", "plain")]
  [InlineData(@"(x)", @"\(x\)")]
  [InlineData(@"back\slash", @"back\\slash")]
  [InlineData("tab\there", "tab?here")]
  [InlineData("Ärger", "?rger")]
  [InlineData("~ and space", "~ and space")]
  [InlineData("", "")]
  public void EscapeText_Text_ReturnsASafeLiteral(string input, string expected)
  {
    Assert.Equal(expected, SyntheticPdf.EscapeText(input));
  }

  [Fact]
  public void CreatePage_NullLines_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SyntheticPdf.CreatePage(null!)); // null! tests the guard.
  }
}