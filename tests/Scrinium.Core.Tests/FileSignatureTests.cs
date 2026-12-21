using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class FileSignatureTests
{
  private static readonly byte[] Ole2Header = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
  private static readonly byte[] ZipHeader = [0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0];
  private static readonly byte[] RtfHeader = [0x7B, 0x5C, 0x72, 0x74, 0x66];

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
  [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, null)]
  public void Matches_WrongOrShortSignature_ReturnsFalse(byte[] header, string? contentType)
  {
    Assert.False(FileSignature.Matches(header, contentType));
  }

  [Theory]
  [InlineData(ContentTypes.Doc)]
  [InlineData(ContentTypes.Xls)]
  [InlineData(ContentTypes.Ppt)]
  [InlineData(ContentTypes.Docx)]
  [InlineData(ContentTypes.Xlsx)]
  [InlineData(ContentTypes.Pptx)]
  public void Matches_Ole2HeaderAgainstOle2OrOoxmlType_ReturnsTrue(string contentType)
  {
    Assert.True(FileSignature.Matches(Ole2Header, contentType));
  }

  [Theory]
  [InlineData(ContentTypes.Doc)]
  [InlineData(ContentTypes.Xls)]
  [InlineData(ContentTypes.Ppt)]
  public void Matches_ZipHeaderAgainstLegacyOle2Type_ReturnsFalse(string contentType)
  {
    Assert.False(FileSignature.Matches(ZipHeader, contentType));
  }

  [Theory]
  [InlineData(ContentTypes.Docx)]
  [InlineData(ContentTypes.Xlsx)]
  [InlineData(ContentTypes.Pptx)]
  [InlineData(ContentTypes.Odt)]
  [InlineData(ContentTypes.Ods)]
  [InlineData(ContentTypes.Odp)]
  public void Matches_ZipHeaderAgainstZipBasedType_ReturnsTrue(string contentType)
  {
    Assert.True(FileSignature.Matches(ZipHeader, contentType));
  }

  [Theory]
  [InlineData(ContentTypes.Odt)]
  [InlineData(ContentTypes.Ods)]
  [InlineData(ContentTypes.Odp)]
  public void Matches_Ole2HeaderAgainstOdfType_ReturnsFalse(string contentType)
  {
    Assert.False(FileSignature.Matches(Ole2Header, contentType));
  }

  [Fact]
  public void Matches_RtfHeaderAgainstRtf_ReturnsTrue()
  {
    Assert.True(FileSignature.Matches(RtfHeader, ContentTypes.Rtf));
  }

  [Fact]
  public void Matches_PlainTextWithNoNulByte_ReturnsTrue()
  {
    // The signature check for TXT is weak by design: anything without a NUL byte looks plausible. The
    // worker's inspector does the strict UTF-8/UTF-16 decode (CONV-1c).
    Assert.True(FileSignature.Matches("%PDF-"u8.ToArray(), ContentTypes.PlainText));
  }

  [Fact]
  public void Matches_PlainTextWithNulByteAndNoBom_ReturnsFalse()
  {
    Assert.False(FileSignature.Matches([0, 1, 2, 3], ContentTypes.PlainText));
  }

  [Theory]
  [InlineData(new byte[] { 0xFF, 0xFE, 0, 0x41 })]
  [InlineData(new byte[] { 0xFE, 0xFF, 0x41, 0 })]
  public void Matches_PlainTextWithUtf16Bom_ReturnsTrue(byte[] header)
  {
    Assert.True(FileSignature.Matches(header, ContentTypes.PlainText));
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void IsOle2_HeaderWithOrWithoutSignature_MatchesExpectation(bool matches)
  {
    Assert.Equal(matches, FileSignature.IsOle2(matches ? Ole2Header : ZipHeader));
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void IsZip_HeaderWithOrWithoutSignature_MatchesExpectation(bool matches)
  {
    Assert.Equal(matches, FileSignature.IsZip(matches ? ZipHeader : Ole2Header));
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void IsRtf_HeaderWithOrWithoutSignature_MatchesExpectation(bool matches)
  {
    Assert.Equal(matches, FileSignature.IsRtf(matches ? RtfHeader : ZipHeader));
  }
}