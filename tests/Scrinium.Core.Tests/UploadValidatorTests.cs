using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class UploadValidatorTests
{
  private static readonly byte[] PdfHeader = "%PDF-1.7"u8.ToArray();
  private static readonly byte[] ZipHeader = [0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0];
  private static readonly byte[] Ole2Header = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
  private static readonly byte[] RtfHeader = [0x7B, 0x5C, 0x72, 0x74, 0x66, 0, 0, 0];
  private static readonly byte[] TxtWithNulHeader = [0, 1, 2, 3, 4, 5, 6, 7];
  private static readonly byte[] Utf16BomHeader = [0xFF, 0xFE, 0, 0x41, 0, 0x42, 0, 0];

  [Theory]
  [InlineData(1L)]
  [InlineData(UploadValidator.MaxFileSizeBytes)]
  public void Validate_ValidPdf_ReturnsNull(long length)
  {
    Assert.Null(UploadValidator.Validate(length, "application/PDF", "scan.pdf", PdfHeader));
  }

  [Theory]
  [InlineData(0L)]
  [InlineData(-1L)]
  public void Validate_EmptyFile_ReturnsError(long length)
  {
    Assert.Equal("No file uploaded or file is empty.", UploadValidator.Validate(length, ContentTypes.Pdf, "scan.pdf", PdfHeader));
  }

  [Fact]
  public void Validate_TooLarge_ReturnsError()
  {
    Assert.Equal("File size exceeds the limit of 50MB.", UploadValidator.Validate(UploadValidator.MaxFileSizeBytes + 1, ContentTypes.Pdf, "scan.pdf", PdfHeader));
  }

  [Theory]
  [InlineData("application/x-made-up")]
  [InlineData("")]
  [InlineData(null)]
  public void Validate_DisallowedType_ReturnsError(string? contentType)
  {
    string? error = UploadValidator.Validate(10, contentType, "file.bin", PdfHeader);

    Assert.NotNull(error);
    Assert.StartsWith("Invalid file type", error, StringComparison.Ordinal);
  }

  [Fact]
  public void Validate_ContentDoesNotMatchType_ReturnsError()
  {
    string? error = UploadValidator.Validate(10, ContentTypes.Png, "photo.png", PdfHeader);

    Assert.Equal("File content does not match the declared type image/png.", error);
  }

  [Fact]
  public void Validate_PdfNamedWithAnUnrelatedExtension_IsStillAccepted()
  {
    Assert.Null(UploadValidator.Validate(10, ContentTypes.Pdf, "export.bin", PdfHeader));
  }

  [Theory]
  [InlineData(ContentTypes.Doc, "report.doc")]
  [InlineData(ContentTypes.Xls, "report.xls")]
  [InlineData(ContentTypes.Ppt, "report.ppt")]
  public void Validate_LegacyOfficeFormatWithOle2Header_IsAccepted(string contentType, string fileName)
  {
    Assert.Null(UploadValidator.Validate(10, contentType, fileName, Ole2Header));
  }

  [Theory]
  [InlineData(ContentTypes.Docx, "report.docx")]
  [InlineData(ContentTypes.Xlsx, "report.xlsx")]
  [InlineData(ContentTypes.Pptx, "report.pptx")]
  public void Validate_OoxmlFormatWithZipHeader_IsAccepted(string contentType, string fileName)
  {
    Assert.Null(UploadValidator.Validate(10, contentType, fileName, ZipHeader));
  }

  [Theory]
  [InlineData(ContentTypes.Odt, "report.odt")]
  [InlineData(ContentTypes.Ods, "report.ods")]
  [InlineData(ContentTypes.Odp, "report.odp")]
  public void Validate_OpenDocumentFormatWithZipHeader_IsAccepted(string contentType, string fileName)
  {
    Assert.Null(UploadValidator.Validate(10, contentType, fileName, ZipHeader));
  }

  [Fact]
  public void Validate_Rtf_IsAccepted()
  {
    Assert.Null(UploadValidator.Validate(10, ContentTypes.Rtf, "report.rtf", RtfHeader));
  }

  [Fact]
  public void Validate_TextRtfAlias_IsNormalizedAndAccepted()
  {
    Assert.Null(UploadValidator.Validate(10, "text/rtf", "report.rtf", RtfHeader));
  }

  [Fact]
  public void Validate_PlainTextUtf8_IsAccepted()
  {
    Assert.Null(UploadValidator.Validate(10, ContentTypes.PlainText, "notes.txt", "hello"u8.ToArray()));
  }

  [Fact]
  public void Validate_PlainTextWithUtf16Bom_IsAccepted()
  {
    Assert.Null(UploadValidator.Validate(10, ContentTypes.PlainText, "notes.txt", Utf16BomHeader));
  }

  [Fact]
  public void Validate_PlainTextWithNulAndNoBom_ReturnsError()
  {
    string? error = UploadValidator.Validate(10, ContentTypes.PlainText, "notes.txt", TxtWithNulHeader);

    Assert.Equal("File content does not match the declared type text/plain.", error);
  }

  [Fact]
  public void Validate_DocxWithOle2Header_IsAccepted()
  {
    // An encrypted OOXML package is an OLE2 file; the worker's inspector finds the password, not the API.
    Assert.Null(UploadValidator.Validate(10, ContentTypes.Docx, "report.docx", Ole2Header));
  }

  [Fact]
  public void Validate_DocWithZipHeader_ReturnsContentMismatchError()
  {
    string? error = UploadValidator.Validate(10, ContentTypes.Doc, "report.doc", ZipHeader);

    Assert.Equal("File content does not match the declared type application/msword.", error);
  }

  [Fact]
  public void Validate_DocxNamedWithAMismatchedExtension_ReturnsExtensionError()
  {
    string? error = UploadValidator.Validate(10, ContentTypes.Docx, "report.pdf", ZipHeader);

    Assert.Equal("The file name's extension does not match its type DOCX.", error);
  }

  [Theory]
  [InlineData(".docm")]
  [InlineData(".dotm")]
  [InlineData(".xlsm")]
  [InlineData(".xltm")]
  [InlineData(".pptm")]
  [InlineData(".potm")]
  [InlineData(".ppsm")]
  public void Validate_MacroEnabledExtension_ReturnsMacroMessage(string extension)
  {
    string? error = UploadValidator.Validate(10, ContentTypes.Docx, "report" + extension, ZipHeader);

    Assert.Equal(UploadValidator.MacroEnabledMessage, error);
  }
}