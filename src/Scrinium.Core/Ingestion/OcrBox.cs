namespace Scrinium.Core.Ingestion;

/// <summary>
/// A box on an OCR'd page image, in pixels from the image's top-left corner, as hOCR's <c>bbox</c> gives it (VIEW-2).
/// </summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The top edge.</param>
/// <param name="Right">The right edge.</param>
/// <param name="Bottom">The bottom edge.</param>
public readonly record struct OcrBox(int Left, int Top, int Right, int Bottom)
{
  /// <summary>The width in pixels.</summary>
  public int Width => Right - Left;

  /// <summary>The height in pixels.</summary>
  public int Height => Bottom - Top;
}