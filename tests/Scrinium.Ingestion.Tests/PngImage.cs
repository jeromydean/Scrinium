namespace Scrinium.Ingestion.Tests;

/// <summary>A PNG read back by <see cref="PngStructure"/>.</summary>
/// <param name="Width">The width from <c>IHDR</c>.</param>
/// <param name="Height">The height from <c>IHDR</c>.</param>
/// <param name="BitDepth">The bit depth from <c>IHDR</c>.</param>
/// <param name="ColorType">The color type from <c>IHDR</c> (2 = RGB).</param>
/// <param name="Interlace">The interlace method from <c>IHDR</c>.</param>
/// <param name="Scanlines">The decompressed image data: per row a filter byte, then pixels.</param>
/// <param name="ChunkTypes">The chunk types in file order.</param>
public sealed record PngImage(int Width, int Height, byte BitDepth, byte ColorType, byte Interlace, byte[] Scanlines, IReadOnlyList<string> ChunkTypes)
{
  /// <summary>Returns the RGB color at (<paramref name="x"/>, <paramref name="y"/>) of an unfiltered 8-bit RGB image.</summary>
  public (byte Red, byte Green, byte Blue) Pixel(int x, int y)
  {
    int index = (y * (1 + (Width * 3))) + 1 + (x * 3);
    return (Scanlines[index], Scanlines[index + 1], Scanlines[index + 2]);
  }
}