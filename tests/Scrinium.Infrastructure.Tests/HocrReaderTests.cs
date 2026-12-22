using System.Xml;
using Scrinium.Core.Ingestion;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public sealed class HocrReaderTests
{
  // Tika 4.3's answer from the OCR preset with Tesseract's hOCR output (docs/benchmarks/VIEW-2.md), trimmed.
  private const string Answer = """
    <?xml version="1.0" encoding="UTF-8"?>
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/><title></title></head>
    <body><div class="page"><div class="ocr">
      <div class="ocr_page" id="page_1" title="image &quot;input&quot;; bbox 0 0 2550 3299; ppageno 0; scan_res 300 300">
       <div class="ocr_carea" id="block_1_1" title="bbox 302 409 1022 539">
        <p class="ocr_par" id="par_1_1" lang="eng" title="bbox 302 409 1022 539">
         <span class="ocr_line" id="line_1_1" title="bbox 304 409 1022 442; baseline 0.002 -5; x_size 38.681633; x_descenders 5.681633; x_ascenders 9">
          <span class="ocrx_word" id="word_1_1" title="bbox 304 409 445 442; x_wconf 96">Invoice</span>
          <span class="ocrx_word" id="word_1_2" title="bbox 461 409 555 442; x_wconf 95">4711</span>
         </span>
         <span class="ocr_header" id="line_1_2" title="bbox 302 499 960 539; baseline 0 -7; x_size 40">
          <span class="ocrx_word" id="word_1_3" title="bbox 302 499 447 532; x_wconf 95" lang="deu">Grösse</span>
          <span class="ocrx_word" id="word_1_4" title="bbox 465 499 536 532; x_wconf 12">  </span>
         </span>
        </p>
       </div>
       <div class="ocr_carea" id="block_1_2" title="bbox 2400 600 2440 1200">
        <p class="ocr_par" id="par_1_2" title="bbox 2400 600 2440 1200">
         <span class="ocr_line" id="line_1_3" title="bbox 2400 600 2440 1200; textangle 90; x_size 30">
          <span class="ocrx_word" id="word_1_5" title="bbox 2400 900 2440 1200; x_wconf 90">Sideways</span>
         </span>
         <span class="ocr_line" id="line_1_4" title="bbox 2400 1300 2440 1400">
          <span class="ocrx_word" id="word_1_6" title="bbox 2400 1300 2440 1400; x_wconf 50"></span>
         </span>
        </p>
       </div>
      </div>
    </div></div>
    </body></html>
    """;

  [Fact]
  public void ReadPdf_HocrAnswer_ReadsThePageSize()
  {
    OcrPage page = Assert.Single(HocrReader.ReadPdf(Answer)!);

    Assert.Equal((2550, 3299), (page.Width, page.Height));
  }

  [Fact]
  public void ReadPdf_HocrAnswer_ReadsLinesOfEveryLineClassAndSkipsEmptyOnes()
  {
    OcrPage page = Assert.Single(HocrReader.ReadPdf(Answer)!);

    Assert.Equal(3, page.Lines.Count);
    Assert.Equal("Invoice 4711\nGrösse\nSideways", page.Text);
  }

  [Fact]
  public void ReadPdf_HocrAnswer_ReadsTheLineBoxBaselineAndLetterSize()
  {
    OcrLine line = HocrReader.ReadPdf(Answer)![0].Lines[0];

    Assert.Equal(new OcrBox(304, 409, 1022, 442), line.Box);
    Assert.Equal((0.002, -5.0), (line.BaselineSlope, line.BaselineOffset));
    Assert.Equal(38.681633, line.XSize, 6);
    Assert.Equal(0, line.TextAngle);
  }

  [Fact]
  public void ReadPdf_HocrAnswer_ReadsEachWordsTextBoxAndConfidence()
  {
    OcrLine line = HocrReader.ReadPdf(Answer)![0].Lines[0];

    Assert.Equal(
      [new OcrWord("Invoice", new OcrBox(304, 409, 445, 442), 96), new OcrWord("4711", new OcrBox(461, 409, 555, 442), 95)],
      line.Words);
  }

  [Fact]
  public void ReadPdf_LineWithATextAngle_ReadsTheAngle()
  {
    OcrLine line = HocrReader.ReadPdf(Answer)![0].Lines[2];

    Assert.Equal(90, line.TextAngle);
  }

  [Theory]
  [InlineData("textangle 270", 270)]
  [InlineData("textangle -90", 270)]
  [InlineData("textangle 180", 180)]
  [InlineData("textangle 360", 0)]
  public void ReadPdf_TextAngles_AreQuarterTurnsCounterClockwise(string angle, int expected)
  {
    string xhtml = Page($"""<span class="ocr_line" title="bbox 0 0 10 10; {angle}"><span class="ocrx_word" title="bbox 0 0 10 10">w</span></span>""");

    Assert.Equal(expected, HocrReader.ReadPdf(xhtml)![0].Lines[0].TextAngle);
  }

  [Fact]
  public void ReadPdf_LineWithoutBaselineOrLetterSize_UsesZero()
  {
    string xhtml = Page("""<span class="ocr_line" title="bbox 0 0 10 10"><span class="ocrx_word" title="bbox 0 0 10 10">w</span></span>""");

    OcrLine line = HocrReader.ReadPdf(xhtml)![0].Lines[0];

    Assert.Equal((0.0, 0.0, 0.0), (line.BaselineSlope, line.BaselineOffset, line.XSize));
    Assert.Equal(0, line.Words[0].Confidence);
  }

  [Fact]
  public void ReadPdf_PageWithNoWords_IsAnEmptyPageOfItsSize()
  {
    string xhtml = Page(string.Empty);

    OcrPage page = Assert.Single(HocrReader.ReadPdf(xhtml)!);

    Assert.Equal((100, 200, string.Empty), (page.Width, page.Height, page.Text));
    Assert.Empty(page.Lines);
  }

  [Fact]
  public void ReadPdf_PageDivWithoutHocr_IsEmpty()
  {
    const string xhtml = """
      <html xmlns="http://www.w3.org/1999/xhtml"><body><div class="page"><div class="ocr"></div></div></body></html>
      """;

    Assert.Same(OcrPage.Empty, Assert.Single(HocrReader.ReadPdf(xhtml)!));
  }

  [Fact]
  public void ReadPdf_TwoPageDivs_ReturnsTwoPages()
  {
    const string xhtml = """
      <html xmlns="http://www.w3.org/1999/xhtml"><body><div class="page"></div><div class="page"></div></body></html>
      """;

    Assert.Equal(2, HocrReader.ReadPdf(xhtml)!.Count);
  }

  [Fact]
  public void ReadPdf_AnswerForAnotherType_ReturnsNull()
  {
    const string xhtml = """
      <html xmlns="http://www.w3.org/1999/xhtml"><head><meta name="Content-Type" content="image/png"/></head><body></body></html>
      """;

    Assert.Null(HocrReader.ReadPdf(xhtml));
  }

  [Theory]
  [InlineData("""<span class="ocr_line" title="baseline 0 0"><span class="ocrx_word" title="bbox 0 0 1 1">w</span></span>""")]
  [InlineData("""<span class="ocr_line" title="bbox 0 0 10 10"><span class="ocrx_word" title="bbox 0 0 1">w</span></span>""")]
  [InlineData("""<span class="ocr_line" title="bbox 0 0 10 10"><span class="ocrx_word" title="bbox 0 0 a 1">w</span></span>""")]
  [InlineData("""<span class="ocr_line"><span class="ocrx_word" title="bbox 0 0 1 1">w</span></span>""")]
  public void ReadPdf_MalformedHocr_ThrowsFormatException(string line)
  {
    Assert.Throws<FormatException>(() => HocrReader.ReadPdf(Page(line)));
  }

  [Fact]
  public void ReadPdf_NotXml_ThrowsXmlException()
  {
    Assert.Throws<XmlException>(() => HocrReader.ReadPdf("<html><body>&ldquo;</body></html>"));
  }

  [Fact]
  public void ReadPdf_Null_ThrowsArgumentNull()
  {
    Assert.Throws<ArgumentNullException>(() => HocrReader.ReadPdf(null!)); // Null is the case under test.
  }

  private static string Page(string lines) =>
    """<html xmlns="http://www.w3.org/1999/xhtml"><body><div class="page"><div class="ocr"><div class="ocr_page" title="bbox 0 0 100 200">"""
    + lines
    + "</div></div></div></body></html>";
}