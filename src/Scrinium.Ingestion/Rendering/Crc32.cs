namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The standard CRC-32 (reflected polynomial <c>0xEDB88320</c>), as PNG chunks require. Written by
/// hand so the mock splitter needs no package.
/// </summary>
public static class Crc32
{
  private static readonly uint[] Table = CreateTable();

  /// <summary>Returns the CRC-32 of <paramref name="data"/>.</summary>
  public static uint Compute(ReadOnlySpan<byte> data)
  {
    uint crc = 0xFFFFFFFFu;
    foreach (byte b in data)
    {
      crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
    }

    return crc ^ 0xFFFFFFFFu;
  }

  private static uint[] CreateTable()
  {
    uint[] table = new uint[256];
    for (uint n = 0; n < table.Length; n++)
    {
      uint c = n;
      for (int k = 0; k < 8; k++)
      {
        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
      }

      table[n] = c;
    }

    return table;
  }
}