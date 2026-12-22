using System.Globalization;
using System.Text.RegularExpressions;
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
  public void CreateDocument_Pages_WritesAValidPdfWithEachPagesNumberLinesAndNote()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateDocument([["Invoice.pdf"], ["second", "page"]]));

    Assert.Contains("/Count 2", text, StringComparison.Ordinal);
    Assert.Equal(
      ["1", "Invoice.pdf", "Page 1 of 2", SyntheticPdf.SyntheticNote, "2", "second", "page", "Page 2 of 2", SyntheticPdf.SyntheticNote],
      PdfStructure.ShownStrings(text));
  }

  [Fact]
  public void CreateDocument_FivePages_PdfiumReadsFivePages()
  {
    byte[] pdf = SyntheticPdf.CreateDocument(Enumerable.Range(0, 5).Select(_ => (IReadOnlyList<string>)[]).ToList());

    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      Assert.Equal(5, renderer.PageCount);
    }
  }

  [Fact]
  public void CreateDocument_NoPages_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SyntheticPdf.CreateDocument([]));
  }

  [Fact]
  public void CreateDocument_NullPage_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SyntheticPdf.CreateDocument([null!])); // null! tests the guard.
  }

  [Fact]
  public void CreatePage_NullLines_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SyntheticPdf.CreatePage(null!)); // null! tests the guard.
  }

  [Fact]
  public void CreateDocument_Pages_HasNoInfoAndTheSameTrailerAsBefore()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateDocument([["a"], ["b"]]));

    // 4 fixed objects and 2 per page, plus the free entry: the trailer is exactly what it was before /Info existed.
    Assert.Contains("trailer\n<< /Size 9 /Root 1 0 R >>\nstartxref\n", text, StringComparison.Ordinal);
    Assert.DoesNotContain("/Info", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_Info_WritesAnInfoObjectTheTrailerPointsTo()
  {
    SyntheticDocumentInfo info = new(Title: "Quarterly report", Author: "Avery Example", Subject: "Status", Keywords: "report, q3", Creator: "Writer", Producer: "Scrinium");

    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["one"], ["two"]], info));

    // 4 fixed objects, 2 per page, then the info dictionary as object 9.
    Assert.Contains("trailer\n<< /Size 10 /Root 1 0 R /Info 9 0 R >>", text, StringComparison.Ordinal);
    Assert.Contains("9 0 obj\n<< /Title (Quarterly report) /Author (Avery Example) /Subject (Status) /Keywords (report, q3) /Creator (Writer) /Producer (Scrinium) >>\nendobj", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_Dates_AreWrittenInPdfFormatInUtc()
  {
    SyntheticDocumentInfo info = new(Created: new DateTimeOffset(2025, 3, 4, 5, 6, 7, TimeSpan.FromHours(2)), Modified: new DateTimeOffset(2025, 12, 31, 23, 0, 0, TimeSpan.Zero));

    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["one"]], info));

    Assert.Contains("<< /CreationDate (D:20250304030607Z) /ModDate (D:20251231230000Z) >>", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_UnsetFields_AreLeftOut()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["one"]], new SyntheticDocumentInfo(Title: "Only a title")));

    Assert.Contains("<< /Title (Only a title) >>", text, StringComparison.Ordinal);
    Assert.DoesNotContain("/Author", text, StringComparison.Ordinal);
    Assert.DoesNotContain("/CreationDate", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_SpecialCharactersInTitle_AreEscapedLikePageText()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["one"]], new SyntheticDocumentInfo(Title: @"a(b)c\d ü")));

    Assert.Contains(@"/Title (a\(b\)c\\d ?)", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_NoInfo_HasNoInfoEntry()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["one"]], null));

    Assert.DoesNotContain("/Info", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_Lines_DrawsEachLineThenThePageFooter()
  {
    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([["# Invoice INV-1", "Total 12.50"], ["Thanks"]], null));

    Assert.Equal(["Invoice INV-1", "Total 12.50", "Page 1 of 2", "Thanks", "Page 2 of 2"], PdfStructure.ShownStrings(text));
    Assert.Contains("/F2 15 Tf", text, StringComparison.Ordinal);
    Assert.DoesNotContain("rg\n", text, StringComparison.Ordinal);
  }

  [Fact]
  public void CreateTextDocument_FullPage_KeepsTheLastLineAboveTheFooter()
  {
    List<string> lines = [.. Enumerable.Range(1, SyntheticPdf.TextLinesPerPage).Select(i => "line " + i.ToString(CultureInfo.InvariantCulture))];

    string text = PdfStructure.AssertValid(SyntheticPdf.CreateTextDocument([lines], null));

    // The last line's baseline (the y of its Td) stays above the footer's 36 pt baseline with room to spare.
    Match last = Regex.Matches(text, @"56 (\d+) Td\n\(line 48\)")[0];
    Assert.True(int.Parse(last.Groups[1].Value, CultureInfo.InvariantCulture) > 50);
  }

  [Fact]
  public void CreateTextDocument_NoPages_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SyntheticPdf.CreateTextDocument([], null));
  }

  [Fact]
  public void CreateTextDocument_NullPages_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SyntheticPdf.CreateTextDocument(null!, null)); // null! tests the guard.
  }

  [Fact]
  public void PdfDate_TimeWithOffset_IsUtcInPdfFormat()
  {
    Assert.Equal("D:20260101000000Z", SyntheticPdf.PdfDate(new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.FromHours(1))));
  }
}