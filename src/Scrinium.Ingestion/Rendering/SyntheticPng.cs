using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Writes small valid PNG files (8-bit RGB) without an imaging library: a solid fill with a darker
/// 2-pixel border. Used by the mock splitter until real rendering exists (ING-1).
/// </summary>
public static class SyntheticPng
{
  /// <summary>The largest allowed width or height, in pixels.</summary>
  public const int MaxSize = 4096;

  /// <summary>The border width, in pixels.</summary>
  public const int BorderWidth = 2;

  private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

  /// <summary>Creates the PNG.</summary>
  /// <param name="width">The width in pixels, 1 to <see cref="MaxSize"/>.</param>
  /// <param name="height">The height in pixels, 1 to <see cref="MaxSize"/>.</param>
  /// <param name="red">The fill's red component.</param>
  /// <param name="green">The fill's green component.</param>
  /// <param name="blue">The fill's blue component.</param>
  /// <returns>The PNG file's bytes.</returns>
  /// <exception cref="ArgumentOutOfRangeException">A size is outside 1 to <see cref="MaxSize"/>.</exception>
  public static byte[] Create(int width, int height, byte red, byte green, byte blue)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxSize);
    ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxSize);

    byte[] header = new byte[13];
    BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
    BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
    header[8] = 8; // bit depth
    header[9] = 2; // color type: RGB
    header[10] = 0; // compression: deflate
    header[11] = 0; // filter method
    header[12] = 0; // no interlace

    using (MemoryStream png = new())
    {
      png.Write(Signature);
      WriteChunk(png, "IHDR", header);
      WriteChunk(png, "IDAT", Compress(Scanlines(width, height, red, green, blue)));
      WriteChunk(png, "IEND", []);
      return png.ToArray();
    }
  }

  /// <summary>Returns the border's shade of a fill component (60 % of it).</summary>
  public static byte Darker(byte component) => (byte)(component * 3 / 5);

  // Each row: filter type 0 (None), then RGB triples.
  private static byte[] Scanlines(int width, int height, byte red, byte green, byte blue)
  {
    int stride = 1 + (width * 3);
    byte[] raw = new byte[stride * height];
    for (int y = 0; y < height; y++)
    {
      int row = y * stride;
      raw[row] = 0;
      for (int x = 0; x < width; x++)
      {
        bool border = x < BorderWidth || y < BorderWidth || x >= width - BorderWidth || y >= height - BorderWidth;
        int pixel = row + 1 + (x * 3);
        raw[pixel] = border ? Darker(red) : red;
        raw[pixel + 1] = border ? Darker(green) : green;
        raw[pixel + 2] = border ? Darker(blue) : blue;
      }
    }

    return raw;
  }

  private static byte[] Compress(byte[] raw)
  {
    using (MemoryStream compressed = new())
    {
      using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
      {
        zlib.Write(raw);
      }

      return compressed.ToArray();
    }
  }

  // Length (big-endian), type, data, then the CRC of type and data.
  private static void WriteChunk(Stream png, string type, byte[] data)
  {
    byte[] typeAndData = new byte[4 + data.Length];
    Encoding.ASCII.GetBytes(type, typeAndData.AsSpan(0, 4));
    data.CopyTo(typeAndData, 4);

    Span<byte> number = stackalloc byte[4];
    BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
    png.Write(number);
    png.Write(typeAndData);
    BinaryPrimitives.WriteUInt32BigEndian(number, Crc32.Compute(typeAndData));
    png.Write(number);
  }
}