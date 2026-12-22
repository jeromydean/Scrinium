using System.IO.Compression;
using System.Text;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

public class SyntheticOfficeFilesTests
{
  private const string AccentedName = "Zoë Brönnimann-Lefèvre";

  private static readonly SyntheticDocumentInfo Properties = new(
    Title: "Price list Q3",
    Author: "Avery Example",
    Keywords: "prices, q3",
    Created: new DateTimeOffset(2025, 7, 1, 9, 30, 0, TimeSpan.Zero));

  [Fact]
  public void Docx_AccentedText_IsKeptInTheDocumentXml()
  {
    byte[] docx = SyntheticOfficeFiles.Docx([["Dear " + AccentedName + ",", "second line"], ["page two"]], null);

    string document = Entry(docx, "word/document.xml");
    Assert.Contains("<w:t>Dear " + AccentedName + ",</w:t>", document, StringComparison.Ordinal);
    Assert.Contains("<w:t>second line</w:t>", document, StringComparison.Ordinal);
    Assert.Contains("<w:br w:type=\"page\"/>", document, StringComparison.Ordinal);
  }

  [Fact]
  public void Txt_AccentedTextWithByteOrderMark_RoundTripsAsUtf8()
  {
    byte[] txt = SyntheticOfficeFiles.Txt("Note for " + AccentedName, byteOrderMark: true);

    Assert.Equal(Encoding.UTF8.GetPreamble(), txt[..3]);
    Assert.Equal("Note for " + AccentedName, Encoding.UTF8.GetString(txt, 3, txt.Length - 3));
  }

  [Fact]
  public void Xlsx_Properties_AreWrittenAsCoreProperties()
  {
    byte[] xlsx = SyntheticOfficeFiles.Xlsx([[["Item", "Price"], ["Widget", "12.50"]]], Properties);

    string core = Entry(xlsx, "docProps/core.xml");
    Assert.Contains("<dc:title>Price list Q3</dc:title>", core, StringComparison.Ordinal);
    Assert.Contains("<dc:creator>Avery Example</dc:creator>", core, StringComparison.Ordinal);
    Assert.Contains("<cp:keywords>prices, q3</cp:keywords>", core, StringComparison.Ordinal);
    Assert.Contains(">2025-07-01T09:30:00+00:00</dcterms:created>", core, StringComparison.Ordinal);
    Assert.Contains("docProps/core.xml", Entry(xlsx, "_rels/.rels"), StringComparison.Ordinal);
    Assert.Contains("/docProps/core.xml", Entry(xlsx, "[Content_Types].xml"), StringComparison.Ordinal);
  }

  [Fact]
  public void Xlsx_Rows_AreWrittenToTheirCells()
  {
    byte[] xlsx = SyntheticOfficeFiles.Xlsx([[["Item", "Price"], ["Widget", "12.50"]]], null);

    string sheet = Entry(xlsx, "xl/worksheets/sheet1.xml");
    Assert.Contains("<c r=\"B1\" t=\"inlineStr\"><is><t>Price</t></is></c>", sheet, StringComparison.Ordinal);
    Assert.Contains("<c r=\"A2\" t=\"inlineStr\"><is><t>Widget</t></is></c>", sheet, StringComparison.Ordinal);
    Assert.False(HasEntry(xlsx, "docProps/core.xml"));
  }

  [Fact]
  public void Pptx_Properties_AreWrittenAsCorePropertiesAndEveryLineIsShown()
  {
    byte[] pptx = SyntheticOfficeFiles.Pptx([["Status", "On track", "Risks: none"]], Properties);

    Assert.Contains("<dc:title>Price list Q3</dc:title>", Entry(pptx, "docProps/core.xml"), StringComparison.Ordinal);
    string slide = Entry(pptx, "ppt/slides/slide1.xml");
    Assert.Contains("<a:t>On track</a:t>", slide, StringComparison.Ordinal);
    Assert.Contains("<a:t>Risks: none</a:t>", slide, StringComparison.Ordinal);
  }

  [Fact]
  public void Odt_Properties_AreWrittenToMetaXmlAndListedInTheManifest()
  {
    byte[] odt = SyntheticOfficeFiles.Odt([["one"], ["two"]], Properties);

    Assert.Contains("<dc:title>Price list Q3</dc:title>", Entry(odt, "meta.xml"), StringComparison.Ordinal);
    Assert.Contains("meta.xml", Entry(odt, "META-INF/manifest.xml"), StringComparison.Ordinal);
    Assert.Equal("mimetype", FirstEntryName(odt));
  }

  [Fact]
  public void Ods_Rows_AreWrittenAsTableRows()
  {
    byte[] ods = SyntheticOfficeFiles.Ods([[["a", "b"], ["c", "d"]]], null);

    string content = Entry(ods, "content.xml");
    Assert.Equal(2, CountOf(content, "<table:table-row>"));
    Assert.Contains("<text:p>d</text:p>", content, StringComparison.Ordinal);
    Assert.False(HasEntry(ods, "meta.xml"));
  }

  [Fact]
  public void Rtf_Lines_AreEscapedOneParagraphEach()
  {
    string rtf = Encoding.ASCII.GetString(SyntheticOfficeFiles.Rtf([@"a{b}c\d", "Zoë"]));

    Assert.Contains(@"a\{b\}c\\d\par", rtf, StringComparison.Ordinal);
    Assert.Contains(@"Zo\u235?\par", rtf, StringComparison.Ordinal);
    Assert.StartsWith(@"{\rtf1", rtf, StringComparison.Ordinal);
  }

  [Fact]
  public void Docx_SameInputTwice_GivesTheSameBytes()
  {
    byte[] first = SyntheticOfficeFiles.Docx([["same"]], Properties);
    byte[] second = SyntheticOfficeFiles.Docx([["same"]], Properties);

    Assert.Equal(first, second);
  }

  [Theory]
  [InlineData("docx")]
  [InlineData("xlsx")]
  [InlineData("pptx")]
  [InlineData("odt")]
  [InlineData("ods")]
  [InlineData("odp")]
  [InlineData("rtf")]
  public void LineOverloads_EveryFormat_PassTheUploadSignatureCheck(string extension)
  {
    (byte[] bytes, string contentType) = extension switch
    {
      "docx" => (SyntheticOfficeFiles.Docx([["x"]], Properties), ContentTypes.Docx),
      "xlsx" => (SyntheticOfficeFiles.Xlsx([[["x"]]], Properties), ContentTypes.Xlsx),
      "pptx" => (SyntheticOfficeFiles.Pptx([["x"]], Properties), ContentTypes.Pptx),
      "odt" => (SyntheticOfficeFiles.Odt([["x"]], Properties), ContentTypes.Odt),
      "ods" => (SyntheticOfficeFiles.Ods([[["x"]]], Properties), ContentTypes.Ods),
      "odp" => (SyntheticOfficeFiles.Odp([["x"]], Properties), ContentTypes.Odp),
      _ => (SyntheticOfficeFiles.Rtf(["x"]), ContentTypes.Rtf),
    };

    Assert.Null(UploadValidator.Validate(bytes.Length, contentType, "sample." + extension, bytes.AsSpan(0, FileSignature.HeaderLength)));
  }

  [Fact]
  public void Docx_NullPage_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SyntheticOfficeFiles.Docx([null!], null)); // null! tests the guard.
  }

  private static string Entry(byte[] zip, string path)
  {
    using (ZipArchive archive = new(new MemoryStream(zip)))
    {
      ZipArchiveEntry entry = archive.GetEntry(path) ?? throw new InvalidOperationException("No entry " + path);
      using (StreamReader reader = new(entry.Open(), Encoding.UTF8))
      {
        return reader.ReadToEnd();
      }
    }
  }

  private static bool HasEntry(byte[] zip, string path)
  {
    using (ZipArchive archive = new(new MemoryStream(zip)))
    {
      return archive.GetEntry(path) is not null;
    }
  }

  private static string FirstEntryName(byte[] zip)
  {
    using (ZipArchive archive = new(new MemoryStream(zip)))
    {
      return archive.Entries[0].FullName;
    }
  }

  private static int CountOf(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;
}