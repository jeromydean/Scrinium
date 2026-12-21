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
  [InlineData(".docx", ContentTypes.OctetStream)]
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
  public void ConvertibleTypes_AreNotAcceptedForUploadYet()
  {
    Assert.Equal(11, ContentTypes.ConvertibleTypes.Count);
    Assert.Empty(ContentTypes.ConvertibleTypes.Intersect(ContentTypes.AllowedUploadTypes));
  }
}