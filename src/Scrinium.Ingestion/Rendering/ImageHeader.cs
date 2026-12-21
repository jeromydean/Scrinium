using System.Buffers.Binary;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// What the renderer needs from a JPEG's or PNG's headers that the decoder doesn't tell: the JPEG's
/// sample precision, components and Adobe marker (to embed it as it is), and the resolution of either.
/// </summary>
/// <param name="Precision">Bits per JPEG sample (8 for nearly every JPEG); 0 for a PNG.</param>
/// <param name="Components">JPEG components: 1 gray, 3 color, 4 CMYK; 0 for a PNG.</param>
/// <param name="HasAdobeMarker"><c>true</c> when the JPEG has an Adobe APP14 segment (its CMYK samples are stored inverted).</param>
/// <param name="DpiX">The horizontal resolution in dots per inch, or <c>null</c> when none is recorded.</param>
/// <param name="DpiY">The vertical resolution in dots per inch, or <c>null</c> when none is recorded.</param>
public sealed record ImageHeader(int Precision, int Components, bool HasAdobeMarker, double? DpiX, double? DpiY)
{
  private const double CentimetersPerInch = 2.54;
  private const double MetersPerInch = 0.0254;

  /// <summary>
  /// Reads a JPEG's markers up to the start of scan: the frame header (SOF), the JFIF density (APP0),
  /// the EXIF resolution (APP1, used when JFIF has none) and the Adobe segment (APP14).
  /// </summary>
  /// <returns>The header, or <c>null</c> when there is no frame header before the data ends.</returns>
  public static ImageHeader? ReadJpeg(ReadOnlySpan<byte> jpeg)
  {
    int precision = 0;
    int components = 0;
    bool adobe = false;
    (double X, double Y)? jfif = null;
    (double X, double Y)? exif = null;

    int position = 2; // after SOI
    while (position + 4 <= jpeg.Length)
    {
      if (jpeg[position] != 0xFF)
      {
        return null;
      }

      byte marker = jpeg[position + 1];
      if (marker == 0xFF)
      {
        position++; // fill byte
        continue;
      }

      if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7)
      {
        position += 2; // markers without a length
        continue;
      }

      if (marker is 0xDA or 0xD9)
      {
        break; // start of scan (or end of image): the headers are over
      }

      int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.Slice(position + 2, 2));
      if (length < 2 || position + 2 + length > jpeg.Length)
      {
        break;
      }

      ReadOnlySpan<byte> segment = jpeg.Slice(position + 4, length - 2);
      switch (marker)
      {
        case 0xE0 when segment.StartsWith("JFIF\0"u8) && segment.Length >= 12:
          jfif = JfifDensity(segment);
          break;
        case 0xE1 when segment.StartsWith("Exif\0\0"u8):
          exif = ExifResolution(segment[6..]);
          break;
        case 0xEE when segment.StartsWith("Adobe"u8):
          adobe = true;
          break;
        case >= 0xC0 and <= 0xCF when marker is not (0xC4 or 0xC8 or 0xCC) && segment.Length >= 6:
          precision = segment[0];
          components = segment[5];
          break;
      }

      position += 2 + length;
    }

    if (components == 0)
    {
      return null;
    }

    (double X, double Y)? dpi = jfif ?? exif;
    return new ImageHeader(precision, components, adobe, dpi?.X, dpi?.Y);
  }

  /// <summary>Reads a PNG's physical pixel size (<c>pHYs</c>, in pixels per meter) as dots per inch.</summary>
  /// <returns>The header with the resolution, or without one when the PNG records none.</returns>
  public static ImageHeader ReadPng(ReadOnlySpan<byte> png)
  {
    int position = 8; // after the signature
    while (position + 12 <= png.Length)
    {
      int length = BinaryPrimitives.ReadInt32BigEndian(png.Slice(position, 4));
      if (length < 0 || position + 12L + length > png.Length)
      {
        break;
      }

      ReadOnlySpan<byte> type = png.Slice(position + 4, 4);
      if (type.SequenceEqual("pHYs"u8) && length >= 9)
      {
        ReadOnlySpan<byte> data = png.Slice(position + 8, length);
        uint x = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
        uint y = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
        if (data[8] == 1 && x > 0 && y > 0)
        {
          return new ImageHeader(0, 0, false, x * MetersPerInch, y * MetersPerInch);
        }

        break;
      }

      if (type.SequenceEqual("IDAT"u8))
      {
        break; // pHYs comes before the image data
      }

      position += 12 + length;
    }

    return new ImageHeader(0, 0, false, null, null);
  }

  // JFIF: version (2), units (1: 0 aspect only, 1 dpi, 2 dots per cm), X density (2), Y density (2).
  private static (double X, double Y)? JfifDensity(ReadOnlySpan<byte> segment)
  {
    byte units = segment[7];
    int x = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(8, 2));
    int y = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(10, 2));
    if (x == 0 || y == 0)
    {
      return null;
    }

    return units switch
    {
      1 => (x, y),
      2 => (x * CentimetersPerInch, y * CentimetersPerInch),
      _ => null,
    };
  }

  // EXIF is a TIFF structure: byte order, 42, offset of IFD0; IFD0 holds XResolution (0x011A),
  // YResolution (0x011B), both RATIONAL, and ResolutionUnit (0x0128: 2 inch, 3 cm; default inch).
  private static (double X, double Y)? ExifResolution(ReadOnlySpan<byte> tiff)
  {
    if (tiff.Length < 8)
    {
      return null;
    }

    bool little = tiff[0] == (byte)'I' && tiff[1] == (byte)'I';
    if (!little && !(tiff[0] == (byte)'M' && tiff[1] == (byte)'M'))
    {
      return null;
    }

    uint ifd = ReadUInt32(tiff, 4, little);
    if (ifd + 2 > tiff.Length)
    {
      return null;
    }

    int count = ReadUInt16(tiff, (int)ifd, little);
    double? x = null;
    double? y = null;
    int unit = 2;
    for (int i = 0; i < count; i++)
    {
      int entry = (int)ifd + 2 + (i * 12);
      if (entry + 12 > tiff.Length)
      {
        break;
      }

      int tag = ReadUInt16(tiff, entry, little);
      switch (tag)
      {
        case 0x011A:
          x = Rational(tiff, ReadUInt32(tiff, entry + 8, little), little);
          break;
        case 0x011B:
          y = Rational(tiff, ReadUInt32(tiff, entry + 8, little), little);
          break;
        case 0x0128:
          unit = ReadUInt16(tiff, entry + 8, little);
          break;
      }
    }

    if (x is not > 0 || y is not > 0)
    {
      return null;
    }

    double factor = unit switch
    {
      2 => 1,
      3 => CentimetersPerInch,
      _ => 0,
    };
    return factor == 0 ? null : (x.Value * factor, y.Value * factor);
  }

  private static double? Rational(ReadOnlySpan<byte> tiff, uint offset, bool little)
  {
    if (offset + 8 > tiff.Length)
    {
      return null;
    }

    uint numerator = ReadUInt32(tiff, (int)offset, little);
    uint denominator = ReadUInt32(tiff, (int)offset + 4, little);
    return denominator == 0 ? null : (double)numerator / denominator;
  }

  private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset, bool little) =>
    little ? BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2)) : BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));

  private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset, bool little) =>
    little ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4)) : BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
}