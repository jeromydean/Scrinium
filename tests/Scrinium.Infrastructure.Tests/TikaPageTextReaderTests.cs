using System.Xml;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public class TikaPageTextReaderTests
{
  [Fact]
  public void Read_PagesWithParagraphs_ReturnsOneTidyTextPerPage()
  {
    string xml = """
      <html xmlns="http://www.w3.org/1999/xhtml"><body>
        <div class="page"><p>  first   line  </p><p>second line</p></div>
        <div class="page"><p>tab&#9;separated&#160;words</p></div>
      </body></html>
      """;

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["first line\nsecond line", "tab separated words"], pages);
  }

  [Fact]
  public void Read_InlineElementsAndLineBreaks_OnlyBlocksAndBreaksEndALine()
  {
    string xml = """<html><body><div class="page"><p>Gamma <b>bold</b> <i>end</i><br/>next</p><ul><li>one</li><li>two</li></ul></div></body></html>""";

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["Gamma bold end\nnext\none\ntwo"], pages);
  }

  [Fact]
  public void Read_Xml11DeclarationAndNullCharacterReference_AreAccepted()
  {
    string xml = "<?xml version=\"1.1\" encoding=\"UTF-8\"?><html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>&#0;</title></head>"
      + "<body><div class=\"page\"><p>a&#0;b&#1;c</p></div></body></html>";

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["a b c"], pages);
  }

  [Theory]
  [InlineData("application/pdf")]
  [InlineData("application/pdf; version=1.4")]
  [InlineData("APPLICATION/PDF")]
  public void ReadPdf_HeadNamesPdf_ReturnsThePages(string contentType)
  {
    string xml = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><meta name=\"Content-Type\" content=\"" + contentType + "\"/><title></title></head>"
      + "<body><div class=\"page\"><p>one</p></div><div class=\"page\"><p/></div></body></html>";

    IReadOnlyList<string>? pages = TikaPageTextReader.ReadPdf(xml);

    Assert.Equal(["one", string.Empty], pages);
  }

  [Theory]
  [InlineData("image/jpeg")]
  [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
  [InlineData("application/pdfx")]
  public void ReadPdf_HeadNamesAnotherType_ReturnsNull(string contentType)
  {
    // Tika 4.x reads the bytes, not the declared type: JPEG bytes sent as a PDF are parsed as a JPEG.
    string xml = "<html><head><meta name=\"Content-Type\" content=\"" + contentType + "\"/></head><body><p>text</p></body></html>";

    Assert.Null(TikaPageTextReader.ReadPdf(xml));
  }

  [Fact]
  public void ReadPdf_NoContentTypeInTheHead_ReturnsThePages()
  {
    string xml = """<html><head><meta name="dc:format" content="image/png"/></head><body><div class="page"><p>x</p></div></body></html>""";

    Assert.Equal(["x"], TikaPageTextReader.ReadPdf(xml));
  }

  [Fact]
  public void ReadPdf_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => TikaPageTextReader.ReadPdf(null!)); // Null is the case under test.
  }

  [Fact]
  public void Read_EmptyAndSelfClosingPages_AreEmptyTexts()
  {
    string xml = """<html><body><div class="page"/><div class="page"><p/></div><div class="page"><p>x</p></div></body></html>""";

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal([string.Empty, string.Empty, "x"], pages);
  }

  [Fact]
  public void Read_AnnotationAndNestedEmbeddedDiv_AreLeftOut()
  {
    string xml = """
      <html><body><div class="page">
        <p>visible</p>
        <div class="annotation"><a href="https://example.test">https://example.test</a></div>
        <div class="embedded" id="note.txt"><p>attached text</p></div>
      </div></body></html>
      """;

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["visible"], pages);
  }

  [Fact]
  public void Read_TopLevelEmbeddedDiv_StopsReadingSoAnAttachedPdfAddsNoPages()
  {
    string xml = """
      <html><body>
        <div class="page"><p>outer one</p></div>
        <div class="page"><p>outer two</p></div>
        <div source="attachment" class="embedded" id="inner.pdf"/>
        <div class="page"><p>inner one</p></div>
      </body></html>
      """;

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["outer one", "outer two"], pages);
  }

  [Fact]
  public void Read_FormFieldsAndOutlineAfterThePages_AreLeftOut()
  {
    string xml = """
      <html><body>
        <div class="page"><p>page</p></div>
        <ul><li>Bookmark</li></ul>
        <div class="acroform"><ol><li>1-1: field value</li></ol></div>
      </body></html>
      """;

    IReadOnlyList<string> pages = TikaPageTextReader.Read(xml);

    Assert.Equal(["page"], pages);
  }

  [Fact]
  public void Read_NoPageDivs_ReturnsEmpty()
  {
    string xml = """<html><body><p>an office document has no pages</p></body></html>""";

    Assert.Empty(TikaPageTextReader.Read(xml));
  }

  [Fact]
  public void Read_NoBody_ReturnsEmpty()
  {
    Assert.Empty(TikaPageTextReader.Read("<html><head/></html>"));
  }

  [Fact]
  public void Read_Dtd_IsRefused()
  {
    string xml = """<?xml version="1.0"?><!DOCTYPE html [<!ENTITY x "boom">]><html><body><div class="page">&x;</div></body></html>""";

    Assert.Throws<XmlException>(() => TikaPageTextReader.Read(xml));
  }

  [Fact]
  public void Read_HtmlNamedEntity_IsNotWellFormed()
  {
    Assert.Throws<XmlException>(() => TikaPageTextReader.Read("<html><body><div class=\"page\">&ldquo;</div></body></html>"));
  }

  [Fact]
  public void Read_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => TikaPageTextReader.Read(null!)); // Null is the case under test.
  }
}