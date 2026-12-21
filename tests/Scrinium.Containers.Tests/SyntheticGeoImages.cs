using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Scrinium.Containers.Tests;

/// <summary>
/// Small images that carry EXIF GPS tags (a made-up position, <see cref="LatitudeDegrees"/> N,
/// <see cref="LongitudeDegrees"/> E), written without an EXIF library, so tests can check that no location
/// reaches the stored metadata (ING-5). The TIFF is built byte by byte; the JPEG is SkiaSharp's with an
/// EXIF segment added after its start marker.
/// </summary>
public static class SyntheticGeoImages
{
  /// <summary>The camera make written into each image (a pair that is not location data).</summary>
  public const string Make = "Scrinium synthetic camera";

  /// <summary>The whole degrees of the made-up latitude.</summary>
  public const int LatitudeDegrees = 12;

  /// <summary>The whole degrees of the made-up longitude.</summary>
  public const int LongitudeDegrees = 34;

  private const ushort TypeByte = 1;
  private const ushort TypeAscii = 2;
  private const ushort TypeShort = 3;
  private const ushort TypeLong = 4;
  private const ushort TypeRational = 5;

  private const ushort TagGpsInfo = 34853;
  private const int TiffHeaderLength = 8;

  /// <summary>A 1×1 grayscale, uncompressed TIFF with a camera make and GPS tags.</summary>
  public static byte[] Tiff()
  {
    // Every value that points somewhere is a LONG, so the sizes don't depend on the values: lay out once with zeros.
    uint gpsOffset = (uint)(TiffHeaderLength + IfdLength(ImageEntries(0, 0)));
    uint pixelOffset = gpsOffset + (uint)IfdLength(GpsEntries());

    using (MemoryStream output = new())
    {
      output.Write(TiffHeader());
      output.Write(Ifd(ImageEntries(pixelOffset, gpsOffset), TiffHeaderLength));
      output.Write(Ifd(GpsEntries(), gpsOffset));
      output.WriteByte(0x80);
      return output.ToArray();
    }
  }

  /// <summary>A 16×16 JPEG with an EXIF segment holding a camera make and GPS tags.</summary>
  public static byte[] Jpeg()
  {
    byte[] jpeg;
    using (SKBitmap bitmap = new(16, 16))
    {
      bitmap.Erase(new SKColor(150, 220, 210));
      using (SKImage image = SKImage.FromBitmap(bitmap))
      using (SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 90))
      {
        jpeg = data.ToArray();
      }
    }

    // Offsets inside the EXIF block count from the start of its TIFF header.
    uint gpsOffset = (uint)(TiffHeaderLength + IfdLength(ExifEntries(0)));
    byte[] exifPrefix = "Exif\0\0"u8.ToArray();
    using (MemoryStream tiff = new())
    {
      tiff.Write(TiffHeader());
      tiff.Write(Ifd(ExifEntries(gpsOffset), TiffHeaderLength));
      tiff.Write(Ifd(GpsEntries(), gpsOffset));

      int segmentLength = 2 + exifPrefix.Length + (int)tiff.Length;
      using (MemoryStream output = new())
      {
        output.Write(jpeg.AsSpan(0, 2)); // SOI
        output.Write([0xFF, 0xE1, (byte)(segmentLength >> 8), (byte)segmentLength]);
        output.Write(exifPrefix);
        output.Write(tiff.ToArray());
        output.Write(jpeg.AsSpan(2));
        return output.ToArray();
      }
    }
  }

  private static byte[] TiffHeader() => [(byte)'I', (byte)'I', 42, 0, TiffHeaderLength, 0, 0, 0];

  private static List<Entry> ImageEntries(uint pixelOffset, uint gpsOffset) =>
  [
    Short(256, 1), // ImageWidth
    Short(257, 1), // ImageLength
    Short(258, 8), // BitsPerSample
    Short(259, 1), // Compression: none
    Short(262, 1), // PhotometricInterpretation: black is zero
    Ascii(271, Make),
    Long(273, pixelOffset), // StripOffsets
    Short(277, 1), // SamplesPerPixel
    Short(278, 1), // RowsPerStrip
    Long(279, 1), // StripByteCounts
    Long(TagGpsInfo, gpsOffset),
  ];

  private static List<Entry> ExifEntries(uint gpsOffset) =>
  [
    Ascii(271, Make),
    Long(TagGpsInfo, gpsOffset),
  ];

  private static List<Entry> GpsEntries() =>
  [
    new(0, TypeByte, 4, [2, 3, 0, 0]), // GPSVersionID
    Ascii(1, "N"),
    Rationals(2, (LatitudeDegrees, 1), (30, 1), (0, 1)),
    Ascii(3, "E"),
    Rationals(4, (LongitudeDegrees, 1), (15, 1), (0, 1)),
  ];

  private static Entry Short(ushort tag, ushort value)
  {
    byte[] data = new byte[2];
    BinaryPrimitives.WriteUInt16LittleEndian(data, value);
    return new Entry(tag, TypeShort, 1, data);
  }

  private static Entry Long(ushort tag, uint value)
  {
    byte[] data = new byte[4];
    BinaryPrimitives.WriteUInt32LittleEndian(data, value);
    return new Entry(tag, TypeLong, 1, data);
  }

  private static Entry Ascii(ushort tag, string value)
  {
    byte[] data = [.. Encoding.ASCII.GetBytes(value), 0];
    return new Entry(tag, TypeAscii, (uint)data.Length, data);
  }

  private static Entry Rationals(ushort tag, params (uint Numerator, uint Denominator)[] values)
  {
    byte[] data = new byte[values.Length * 8];
    for (int i = 0; i < values.Length; i++)
    {
      BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i * 8), values[i].Numerator);
      BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan((i * 8) + 4), values[i].Denominator);
    }

    return new Entry(tag, TypeRational, (uint)values.Length, data);
  }

  // The IFD itself, then the values that don't fit in 4 bytes, each padded to an even length.
  private static int IfdLength(List<Entry> entries) =>
    2 + (12 * entries.Count) + 4 + entries.Where(e => e.Data.Length > 4).Sum(e => Even(e.Data.Length));

  private static byte[] Ifd(List<Entry> entries, uint offset)
  {
    byte[] result = new byte[IfdLength(entries)];
    Span<byte> span = result;
    BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)entries.Count);
    int overflow = 2 + (12 * entries.Count) + 4; // the next-IFD offset stays 0
    for (int i = 0; i < entries.Count; i++)
    {
      Entry entry = entries[i];
      Span<byte> slot = span.Slice(2 + (12 * i), 12);
      BinaryPrimitives.WriteUInt16LittleEndian(slot, entry.Tag);
      BinaryPrimitives.WriteUInt16LittleEndian(slot[2..], entry.Type);
      BinaryPrimitives.WriteUInt32LittleEndian(slot[4..], entry.Count);
      if (entry.Data.Length <= 4)
      {
        entry.Data.CopyTo(slot[8..]);
        continue;
      }

      BinaryPrimitives.WriteUInt32LittleEndian(slot[8..], offset + (uint)overflow);
      entry.Data.CopyTo(span[overflow..]);
      overflow += Even(entry.Data.Length);
    }

    return result;
  }

  private static int Even(int length) => length + (length % 2);

  private sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Data);
}