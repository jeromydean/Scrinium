namespace Scrinium.Ingestion.Rendering;

/// <summary>An 8-bit gray image without row padding: 0 is black, 255 is white.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">The samples, row by row; <c>Width × Height</c> bytes.</param>
public sealed record GrayImage(int Width, int Height, byte[] Pixels);