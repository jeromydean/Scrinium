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

  // CONV-1c: OLE2 compound files (legacy DOC/XLS/PPT, and an encrypted OOXML package), ZIP (OOXML and
  // ODF packages), and RTF.
  private static readonly byte[] Ole2Magic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
  private static readonly byte[] ZipMagic = [0x50, 0x4B, 0x03, 0x04];
  private static readonly byte[] RtfMagic = [0x7B, 0x5C, 0x72, 0x74, 0x66];
  private static readonly byte[] Utf16LittleEndianBom = [0xFF, 0xFE];
  private static readonly byte[] Utf16BigEndianBom = [0xFE, 0xFF];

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
      "APPLICATION/MSWORD" or "APPLICATION/VND.MS-EXCEL" or "APPLICATION/VND.MS-POWERPOINT" => IsOle2(header),
      "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.WORDPROCESSINGML.DOCUMENT"
        or "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.SPREADSHEETML.SHEET"
        or "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.PRESENTATIONML.PRESENTATION" => IsOle2(header) || IsZip(header),
      "APPLICATION/RTF" => IsRtf(header),
      "APPLICATION/VND.OASIS.OPENDOCUMENT.TEXT"
        or "APPLICATION/VND.OASIS.OPENDOCUMENT.SPREADSHEET"
        or "APPLICATION/VND.OASIS.OPENDOCUMENT.PRESENTATION" => IsZip(header),
      "TEXT/PLAIN" => IsPlausibleText(header),
      _ => false,
    };
  }

  /// <summary>Returns whether <paramref name="header"/> starts with the OLE2 (compound file) signature.</summary>
  public static bool IsOle2(ReadOnlySpan<byte> header) => header.StartsWith(Ole2Magic);

  /// <summary>Returns whether <paramref name="header"/> starts with the ZIP local file header signature.</summary>
  public static bool IsZip(ReadOnlySpan<byte> header) => header.StartsWith(ZipMagic);

  /// <summary>Returns whether <paramref name="header"/> starts with the RTF signature (<c>{\rtf</c>).</summary>
  public static bool IsRtf(ReadOnlySpan<byte> header) => header.StartsWith(RtfMagic);

  // TXT has no signature: a UTF-16 BOM is accepted outright (NUL bytes are then expected); otherwise the
  // header must hold no NUL byte, which rejects UTF-16 without a BOM and most binaries early.
  private static bool IsPlausibleText(ReadOnlySpan<byte> header) =>
    header.StartsWith(Utf16LittleEndianBom) || header.StartsWith(Utf16BigEndianBom) || !header.Contains((byte)0);
}