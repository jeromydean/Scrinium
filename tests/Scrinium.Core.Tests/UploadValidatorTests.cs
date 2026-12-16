using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class UploadValidatorTests
{
  private static readonly byte[] PdfHeader = "%PDF-1.7"u8.ToArray();

  [Theory]
  [InlineData(1L)]
  [InlineData(UploadValidator.MaxFileSizeBytes)]
  public void Validate_ValidPdf_ReturnsNull(long length)
  {
    Assert.Null(UploadValidator.Validate(length, "application/PDF", PdfHeader));
  }

  [Theory]
  [InlineData(0L)]
  [InlineData(-1L)]
  public void Validate_EmptyFile_ReturnsError(long length)
  {
    Assert.Equal("No file uploaded or file is empty.", UploadValidator.Validate(length, ContentTypes.Pdf, PdfHeader));
  }

  [Fact]
  public void Validate_TooLarge_ReturnsError()
  {
    Assert.Equal("File size exceeds the limit of 50MB.", UploadValidator.Validate(UploadValidator.MaxFileSizeBytes + 1, ContentTypes.Pdf, PdfHeader));
  }

  [Theory]
  [InlineData("text/plain")]
  [InlineData("")]
  [InlineData(null)]
  public void Validate_DisallowedType_ReturnsError(string? contentType)
  {
    string? error = UploadValidator.Validate(10, contentType, PdfHeader);

    Assert.NotNull(error);
    Assert.StartsWith("Invalid file type", error, StringComparison.Ordinal);
  }

  [Fact]
  public void Validate_ContentDoesNotMatchType_ReturnsError()
  {
    string? error = UploadValidator.Validate(10, ContentTypes.Png, PdfHeader);

    Assert.Equal("File content does not match the declared type image/png.", error);
  }
}