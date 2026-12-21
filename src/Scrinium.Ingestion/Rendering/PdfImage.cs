namespace Scrinium.Ingestion.Rendering;

/// <summary>An image XObject for <see cref="PdfImagePage"/>: the encoded samples and how to read them.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="ColorSpace">The PDF color space name, e.g. <c>/DeviceRGB</c>.</param>
/// <param name="BitsPerComponent">Bits per sample: 1 or 8.</param>
/// <param name="Filter">The PDF filter of <paramref name="Data"/>: <c>/DCTDecode</c> (JPEG as it is) or <c>/FlateDecode</c>.</param>
/// <param name="Data">The encoded samples.</param>
/// <param name="Decode">The <c>/Decode</c> array, e.g. <c>[1 0]</c> for a 1-bit image where 0 is white; <c>null</c> for the default.</param>
/// <param name="SoftMask">An 8-bit gray alpha channel, or <c>null</c> for an opaque image.</param>
public sealed record PdfImage(
  int Width,
  int Height,
  string ColorSpace,
  int BitsPerComponent,
  string Filter,
  byte[] Data,
  IReadOnlyList<double>? Decode = null,
  PdfImage? SoftMask = null)
{
  /// <summary>The filter name for JPEG data embedded as it is.</summary>
  public const string DctDecode = "/DCTDecode";

  /// <summary>The filter name for zlib-compressed samples.</summary>
  public const string FlateDecode = "/FlateDecode";
}