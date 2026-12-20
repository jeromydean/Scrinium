using System.Globalization;
using Material.Icons;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests.Views;

public sealed class ContentTypeIconConverterTests
{
  [Theory]
  [InlineData("application/pdf", MaterialIconKind.FilePdfBox)]
  [InlineData("APPLICATION/PDF", MaterialIconKind.FilePdfBox)]
  [InlineData("image/png", MaterialIconKind.FileImageOutline)]
  [InlineData("image/tiff", MaterialIconKind.FileImageOutline)]
  [InlineData("text/plain", MaterialIconKind.FileDocumentOutline)]
  [InlineData("", MaterialIconKind.FileDocumentOutline)]
  [InlineData(null, MaterialIconKind.FileDocumentOutline)]
  public void For_ContentType_ReturnsItsIcon(string? contentType, MaterialIconKind expected)
  {
    Assert.Equal(expected, ContentTypeIconConverter.For(contentType));
  }

  [Fact]
  public void Convert_NotAString_ReturnsTheDocumentIcon()
  {
    object? icon = ContentTypeIconConverter.Instance.Convert(42, typeof(MaterialIconKind), null, CultureInfo.InvariantCulture);

    Assert.Equal(MaterialIconKind.FileDocumentOutline, icon);
  }

  [Fact]
  public void ConvertBack_Always_Throws()
  {
    Assert.Throws<NotSupportedException>(() =>
      ContentTypeIconConverter.Instance.ConvertBack(MaterialIconKind.FilePdfBox, typeof(string), null, CultureInfo.InvariantCulture));
  }
}