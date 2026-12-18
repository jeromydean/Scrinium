using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// Reads an 8-bit RGB PNG back without an imaging library, asserting the signature and every
/// chunk's CRC on the way.
/// </summary>
public static class PngStructure
{
  private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

  /// <summary>Asserts that <paramref name="png"/> is valid and returns what it holds.</summary>
  public static PngImage AssertValid(byte[] png)
  {
    ArgumentNullException.ThrowIfNull(png);
    Assert.Equal(Signature, png[..8]);

    List<string> chunkTypes = [];
    byte[]? header = null;
    using (MemoryStream idat = new())
    {
      int position = 8;
      while (position < png.Length)
      {
        int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position, 4));
        ReadOnlySpan<byte> typeAndData = png.AsSpan(position + 4, 4 + length);
        uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + length, 4));
        string type = Encoding.ASCII.GetString(typeAndData[..4]);
        Assert.True(Crc32.Compute(typeAndData) == crc, $"Bad CRC in chunk {type}.");
        chunkTypes.Add(type);
        if (type == "IHDR")
        {
          header = typeAndData[4..].ToArray();
        }
        else if (type == "IDAT")
        {
          idat.Write(typeAndData[4..]);
        }

        position += 12 + length;
      }

      Assert.Equal(png.Length, position);
      Assert.Equal("IHDR", chunkTypes[0]);
      Assert.Equal("IEND", chunkTypes[^1]);
      Assert.NotNull(header);

      idat.Position = 0;
      using (ZLibStream zlib = new(idat, CompressionMode.Decompress))
      using (MemoryStream raw = new())
      {
        zlib.CopyTo(raw);
        return new PngImage(
          BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(0, 4)),
          BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4, 4)),
          header[8],
          header[9],
          header[12],
          raw.ToArray(),
          chunkTypes);
      }
    }
  }
}