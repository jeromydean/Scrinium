using System.Globalization;
using System.IO.Compression;
using System.Text;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Conversion;

namespace Scrinium.Ingestion.Tests;

public class OfficeFileInspectorTests
{
  private static readonly byte[] Ole2Header = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0];

  private readonly OfficeFileInspector _inspector = new();

  [Fact]
  public void Prepare_ValidDocx_ReturnsItUnchanged()
  {
    byte[] docx = SyntheticOfficeFiles.Docx(["Page 1"]);
    Assert.Equal(docx, _inspector.Prepare(docx, ContentTypes.Docx).ToArray());
  }

  [Fact]
  public void Prepare_ValidXlsx_ReturnsItUnchanged()
  {
    byte[] xlsx = SyntheticOfficeFiles.Xlsx(["Sheet 1"]);
    Assert.Equal(xlsx, _inspector.Prepare(xlsx, ContentTypes.Xlsx).ToArray());
  }

  [Fact]
  public void Prepare_ValidPptx_ReturnsItUnchanged()
  {
    byte[] pptx = SyntheticOfficeFiles.Pptx(["Slide 1"]);
    Assert.Equal(pptx, _inspector.Prepare(pptx, ContentTypes.Pptx).ToArray());
  }

  [Fact]
  public void Prepare_ValidOdt_ReturnsItUnchanged()
  {
    byte[] odt = SyntheticOfficeFiles.Odt(["Page 1"]);
    Assert.Equal(odt, _inspector.Prepare(odt, ContentTypes.Odt).ToArray());
  }

  [Fact]
  public void Prepare_ValidOds_ReturnsItUnchanged()
  {
    byte[] ods = SyntheticOfficeFiles.Ods(["Sheet 1"]);
    Assert.Equal(ods, _inspector.Prepare(ods, ContentTypes.Ods).ToArray());
  }

  [Fact]
  public void Prepare_ValidOdp_ReturnsItUnchanged()
  {
    byte[] odp = SyntheticOfficeFiles.Odp(["Slide 1"]);
    Assert.Equal(odp, _inspector.Prepare(odp, ContentTypes.Odp).ToArray());
  }

  [Theory]
  [InlineData(ContentTypes.Docx)]
  [InlineData(ContentTypes.Xlsx)]
  [InlineData(ContentTypes.Pptx)]
  public void Prepare_OoxmlWithOle2Header_ThrowsPasswordMessage(string contentType)
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(Ole2Header, contentType));
    Assert.Equal(ConversionLimits.PasswordProtectedMessage, ex.Message);
  }

  [Fact]
  public void Prepare_DocxWithMacroEnabledMainPart_ThrowsMacroMessage()
  {
    byte[] zip = BuildZip(
      ("[Content_Types].xml", """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.ms-word.document.macroEnabled.main+xml"/></Types>
        """),
      ("_rels/.rels", """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
        """),
      ("word/document.xml", """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body/></w:document>
        """));

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
    Assert.Equal(UploadValidator.MacroEnabledMessage, ex.Message);
  }

  [Fact]
  public void Prepare_DocxWithVbaProjectEntry_ThrowsMacroMessage()
  {
    byte[] zip = AppendEntry(SyntheticOfficeFiles.Docx(["Page 1"]), "word/vbaProject.bin", "not really a macro");

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
    Assert.Equal(UploadValidator.MacroEnabledMessage, ex.Message);
  }

  [Fact]
  public void Prepare_XlsxDeclaredAsDocx_ThrowsWrongFamilyMessage()
  {
    byte[] xlsx = SyntheticOfficeFiles.Xlsx(["Sheet 1"]);

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(xlsx, ContentTypes.Docx));
    Assert.Equal(ConversionLimits.WrongFamilyMessage("DOCX"), ex.Message);
  }

  [Fact]
  public void Prepare_OdsDeclaredAsOdt_ThrowsWrongFamilyMessage()
  {
    byte[] ods = SyntheticOfficeFiles.Ods(["Sheet 1"]);

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(ods, ContentTypes.Odt));
    Assert.Equal(ConversionLimits.WrongFamilyMessage("ODT"), ex.Message);
  }

  [Fact]
  public void Prepare_OdtManifestWithEncryptionData_ThrowsPasswordMessage()
  {
    byte[] zip = BuildZip(
      ("mimetype", "application/vnd.oasis.opendocument.text"),
      ("META-INF/manifest.xml", """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3"><manifest:file-entry manifest:full-path="/" manifest:media-type="application/vnd.oasis.opendocument.text"/><manifest:encryption-data manifest:checksum-type="SHA1"><manifest:algorithm manifest:algorithm-name="Blowfish"/></manifest:encryption-data></manifest:manifest>
        """),
      ("content.xml", "<office:document-content/>"));

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Odt));
    Assert.Equal(ConversionLimits.PasswordProtectedMessage, ex.Message);
  }

  [Fact]
  public void Prepare_ZipWithTooManyEntries_ThrowsDamagedOrTooLargeMessage()
  {
    byte[] zip;
    using (MemoryStream output = new())
    {
      using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
      {
        for (int i = 0; i <= ConversionLimits.MaxZipEntries; i++)
        {
          archive.CreateEntry(i.ToString(CultureInfo.InvariantCulture) + ".txt");
        }
      }

      zip = output.ToArray();
    }

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
    Assert.Equal(ConversionLimits.DamagedOrTooLargeMessage, ex.Message);
  }

  [Fact]
  public void Prepare_ContentTypesPartOverSizeLimit_ThrowsDamagedOrTooLargeMessage()
  {
    string hugeContent = new('A', (int)ConversionLimits.MaxZipPartBytes + 1);
    byte[] zip = BuildZip(("[Content_Types].xml", hugeContent));

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
    Assert.Equal(ConversionLimits.DamagedOrTooLargeMessage, ex.Message);
  }

  [Fact]
  public void Prepare_ContentTypesWithDtd_IsRejected()
  {
    const string WithDtd = """
      <?xml version="1.0"?><!DOCTYPE Types [<!ENTITY x "y">]><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>
      """;
    byte[] zip = BuildZip(("[Content_Types].xml", WithDtd));

    Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
  }

  [Fact]
  public void Prepare_MissingContentTypesPart_ThrowsDamagedMessage()
  {
    byte[] zip = BuildZip(("word/document.xml", "<w:document/>"));

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(zip, ContentTypes.Docx));
    Assert.Equal(ConversionLimits.DamagedOrNotAMessage("DOCX"), ex.Message);
  }

  [Fact]
  public void Prepare_Utf8TextWithoutBom_ReturnsUtf8WithBom()
  {
    byte[] input = Encoding.UTF8.GetBytes("Hello, café");

    byte[] result = _inspector.Prepare(input, ContentTypes.PlainText).ToArray();

    Assert.Equal([.. Encoding.UTF8.GetPreamble(), .. input], result);
  }

  [Fact]
  public void Prepare_Utf16LittleEndianTextWithBom_ReturnsUtf8WithBom()
  {
    byte[] body = Encoding.Unicode.GetBytes("Hello");
    byte[] input = [0xFF, 0xFE, .. body];

    byte[] result = _inspector.Prepare(input, ContentTypes.PlainText).ToArray();

    Assert.Equal([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Hello")], result);
  }

  [Fact]
  public void Prepare_Utf16BigEndianTextWithBom_ReturnsUtf8WithBom()
  {
    byte[] body = Encoding.BigEndianUnicode.GetBytes("Hello");
    byte[] input = [0xFE, 0xFF, .. body];

    byte[] result = _inspector.Prepare(input, ContentTypes.PlainText).ToArray();

    Assert.Equal([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Hello")], result);
  }

  [Fact]
  public void Prepare_InvalidUtf8Text_ThrowsTextEncodingMessage()
  {
    byte[] input = [0x68, 0x65, 0x6C, 0x6C, 0x6F, 0xC3, 0x28];

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(input, ContentTypes.PlainText));
    Assert.Equal(ConversionLimits.TextEncodingMessage, ex.Message);
  }

  [Fact]
  public void Prepare_TextWithNulByteAndNoBom_ThrowsTextEncodingMessage()
  {
    byte[] input = [0x68, 0x65, 0, 0x6C, 0x6C, 0x6F];

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => _inspector.Prepare(input, ContentTypes.PlainText));
    Assert.Equal(ConversionLimits.TextEncodingMessage, ex.Message);
  }

  private static byte[] AppendEntry(byte[] zipBytes, string path, string content)
  {
    using (MemoryStream stream = new())
    {
      stream.Write(zipBytes);
      stream.Position = 0;
      using (ZipArchive archive = new(stream, ZipArchiveMode.Update, leaveOpen: true))
      {
        ZipArchiveEntry entry = archive.CreateEntry(path);
        using (Stream entryStream = entry.Open())
        {
          entryStream.Write(Encoding.UTF8.GetBytes(content));
        }
      }

      return stream.ToArray();
    }
  }

  private static byte[] BuildZip(params (string Path, string Content)[] entries)
  {
    using (MemoryStream output = new())
    {
      using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
      {
        foreach ((string path, string content) in entries)
        {
          ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
          using (Stream stream = entry.Open())
          {
            stream.Write(new UTF8Encoding(false).GetBytes(content));
          }
        }
      }

      return output.ToArray();
    }
  }
}