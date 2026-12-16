using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class FileSignatureTests
{
  [Theory]
  [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, ContentTypes.Pdf)]
  [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, ContentTypes.Jpeg)]
  [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, ContentTypes.Png)]
  [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00 }, ContentTypes.Tiff)]
  [InlineData(new byte[] { 0x4D, 0x4D, 0x00, 0x2A }, "IMAGE/TIFF")]
  public void Matches_CorrectSignature_ReturnsTrue(byte[] header, string contentType)
  {
    Assert.True(FileSignature.Matches(header, contentType));
  }

  [Theory]
  [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, ContentTypes.Pdf)]
  [InlineData(new byte[] { 0x25, 0x50 }, ContentTypes.Pdf)]
  [InlineData(new byte[0], ContentTypes.Png)]
  [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, "text/plain")]
  [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, null)]
  public void Matches_WrongOrShortSignature_ReturnsFalse(byte[] header, string? contentType)
  {
    Assert.False(FileSignature.Matches(header, contentType));
  }
}