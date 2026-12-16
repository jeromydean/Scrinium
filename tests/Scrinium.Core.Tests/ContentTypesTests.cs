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
}