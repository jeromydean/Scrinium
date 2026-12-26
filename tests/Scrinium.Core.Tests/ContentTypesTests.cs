using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class ContentTypesTests
{
  [Theory]
  [InlineData(".pdf", ContentTypes.Pdf)]
  [InlineData("PDF", ContentTypes.Pdf)]
  [InlineData(".jpg", ContentTypes.Jpeg)]
  [InlineData(".JPEG", ContentTypes.Jpeg)]
  [InlineData(".png", ContentTypes.Png)]
  [InlineData(".tif", ContentTypes.Tiff)]
  [InlineData("tiff", ContentTypes.Tiff)]
  [InlineData(".doc", ContentTypes.Doc)]
  [InlineData(".docx", ContentTypes.Docx)]
  [InlineData(".RTF", ContentTypes.Rtf)]
  [InlineData(".odt", ContentTypes.Odt)]
  [InlineData(".txt", ContentTypes.PlainText)]
  [InlineData(".xls", ContentTypes.Xls)]
  [InlineData(".xlsx", ContentTypes.Xlsx)]
  [InlineData(".ods", ContentTypes.Ods)]
  [InlineData(".ppt", ContentTypes.Ppt)]
  [InlineData(".pptx", ContentTypes.Pptx)]
  [InlineData(".odp", ContentTypes.Odp)]
  [InlineData(".docm", ContentTypes.OctetStream)]
  [InlineData("", ContentTypes.OctetStream)]
  [InlineData(null, ContentTypes.OctetStream)]
  public void FromExtension_Extension_ReturnsExpectedMimeType(string? extension, string expected)
  {
    Assert.Equal(expected, ContentTypes.FromExtension(extension));
  }

  [Theory]
  [InlineData(ContentTypes.Doc, ".doc")]
  [InlineData(ContentTypes.Docx, ".docx")]
  [InlineData(ContentTypes.Rtf, ".rtf")]
  [InlineData(ContentTypes.Odt, ".odt")]
  [InlineData(ContentTypes.PlainText, ".txt")]
  [InlineData(ContentTypes.Xls, ".xls")]
  [InlineData(ContentTypes.Xlsx, ".xlsx")]
  [InlineData(ContentTypes.Ods, ".ods")]
  [InlineData(ContentTypes.Ppt, ".ppt")]
  [InlineData(ContentTypes.Pptx, ".pptx")]
  [InlineData(ContentTypes.Odp, ".odp")]
  public void ConversionExtension_ConvertibleType_ReturnsItsCanonicalExtensionAndNeedsConversion(string contentType, string expected)
  {
    Assert.Equal(expected, ContentTypes.ConversionExtension(contentType));
    Assert.True(ContentTypes.NeedsConversion(contentType));
  }

  [Theory]
  [InlineData(ContentTypes.Pdf)]
  [InlineData(ContentTypes.Jpeg)]
  [InlineData(ContentTypes.Png)]
  [InlineData(ContentTypes.Tiff)]
  [InlineData(ContentTypes.OctetStream)]
  [InlineData("")]
  public void NeedsConversion_TypeWithPagesOrUnknown_IsFalse(string contentType)
  {
    Assert.False(ContentTypes.NeedsConversion(contentType));
  }

  [Fact]
  public void NeedsConversion_DifferentCase_IsTrue()
  {
    Assert.True(ContentTypes.NeedsConversion("Application/MSWord"));
  }

  [Fact]
  public void ConversionExtension_TypeThatIsNotConverted_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => ContentTypes.ConversionExtension(ContentTypes.Pdf));
  }

  [Fact]
  public void NeedsConversion_Null_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => ContentTypes.NeedsConversion(null!));
  }

  [Fact]
  public void ConvertibleTypes_AreDisjointFromAllowedUploadTypes()
  {
    Assert.Equal(11, ContentTypes.ConvertibleTypes.Count);
    Assert.Empty(ContentTypes.ConvertibleTypes.Intersect(ContentTypes.AllowedUploadTypes));
  }

  [Theory]
  [InlineData("application/PDF", ContentTypes.Pdf)]
  [InlineData("  application/pdf  ", ContentTypes.Pdf)]
  [InlineData("text/plain; charset=utf-8", ContentTypes.PlainText)]
  [InlineData("text/rtf", ContentTypes.Rtf)]
  [InlineData("TEXT/RTF", ContentTypes.Rtf)]
  [InlineData(ContentTypes.Rtf, ContentTypes.Rtf)]
  [InlineData("", "")]
  [InlineData(null, "")]
  public void Normalize_Declared_ReturnsCanonicalType(string? declared, string expected)
  {
    Assert.Equal(expected, ContentTypes.Normalize(declared));
  }

  [Theory]
  [InlineData(ContentTypes.Docx, "DOCX")]
  [InlineData(ContentTypes.Pdf, "PDF")]
  [InlineData(ContentTypes.OctetStream, ContentTypes.OctetStream)]
  public void DisplayName_ContentType_ReturnsItsName(string contentType, string expected)
  {
    Assert.Equal(expected, ContentTypes.DisplayName(contentType));
  }

  [Fact]
  public void AllAcceptedDisplayNames_Always_ListsEveryFormatInOrder()
  {
    Assert.Equal(["PDF", "JPEG", "PNG", "TIFF", "DOC", "DOCX", "RTF", "ODT", "TXT", "XLS", "XLSX", "ODS", "PPT", "PPTX", "ODP"], ContentTypes.AllAcceptedDisplayNames);
  }

  [Theory]
  [InlineData(ContentTypes.Pdf, "PDF")]
  [InlineData(ContentTypes.Jpeg, "JPEG")]
  [InlineData(ContentTypes.Png, "PNG")]
  [InlineData(ContentTypes.Tiff, "TIFF")]
  [InlineData(ContentTypes.Doc, "DOC")]
  [InlineData(ContentTypes.Docx, "DOCX")]
  [InlineData(ContentTypes.Rtf, "RTF")]
  [InlineData(ContentTypes.Odt, "ODT")]
  [InlineData(ContentTypes.PlainText, "TXT")]
  [InlineData(ContentTypes.Xls, "XLS")]
  [InlineData(ContentTypes.Xlsx, "XLSX")]
  [InlineData(ContentTypes.Ods, "ODS")]
  [InlineData(ContentTypes.Ppt, "PPT")]
  [InlineData(ContentTypes.Pptx, "PPTX")]
  [InlineData(ContentTypes.Odp, "ODP")]
  [InlineData("text/plain; charset=utf-8", "TXT")]
  [InlineData(" APPLICATION/PDF ", "PDF")]
  [InlineData("text/rtf", "RTF")]
  public void ShortLabel_KnownType_ReturnsItsLabel(string contentType, string expected)
  {
    Assert.Equal(expected, ContentTypes.ShortLabel(contentType));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("application/zip")]
  [InlineData(ContentTypes.OctetStream)]
  public void ShortLabel_BlankOrUnknownType_ReturnsNull(string? contentType)
  {
    Assert.Null(ContentTypes.ShortLabel(contentType));
  }

  [Fact]
  public void Groups_EveryAcceptedType_IsInExactlyOneGroup()
  {
    IEnumerable<string> accepted = ContentTypes.AllowedUploadTypes.Concat(ContentTypes.ConvertibleTypes);

    Assert.Equal(accepted.Order(StringComparer.Ordinal), ContentTypes.Groups.SelectMany(g => g.ContentTypes).Order(StringComparer.Ordinal));
  }
}