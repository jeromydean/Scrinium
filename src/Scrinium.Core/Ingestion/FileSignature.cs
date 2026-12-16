namespace Scrinium.Core.Ingestion;

/// <summary>
/// Checks a file's leading bytes ("magic numbers") so the declared content type
/// sent by the client is not trusted on its own.
/// </summary>
public static class FileSignature
{
  /// <summary>The number of leading bytes needed by <see cref="Matches"/>.</summary>
  public const int HeaderLength = 8;

  private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
  private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];
  private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
  private static readonly byte[] TiffLittleEndianMagic = [0x49, 0x49, 0x2A, 0x00];
  private static readonly byte[] TiffBigEndianMagic = [0x4D, 0x4D, 0x00, 0x2A];

  /// <summary>Returns whether <paramref name="header"/> starts with the signature of <paramref name="contentType"/>.</summary>
  /// <param name="header">The first bytes of the file.</param>
  /// <param name="contentType">The declared MIME type.</param>
  /// <returns><c>true</c> when the bytes match the declared type.</returns>
  public static bool Matches(ReadOnlySpan<byte> header, string? contentType)
  {
    return contentType?.ToUpperInvariant() switch
    {
      "APPLICATION/PDF" => header.StartsWith(PdfMagic),
      "IMAGE/JPEG" => header.StartsWith(JpegMagic),
      "IMAGE/PNG" => header.StartsWith(PngMagic),
      "IMAGE/TIFF" => header.StartsWith(TiffLittleEndianMagic) || header.StartsWith(TiffBigEndianMagic),
      _ => false,
    };
  }
}