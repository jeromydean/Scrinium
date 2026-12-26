using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>Turns a decoded image into the gray page image barcodes are read from (ING-8): turned upright, flattened onto white, at the size of a page rendered for OCR.</summary>
public static class GrayRendition
{
  /// <summary>Creates the page image.</summary>
  /// <param name="bitmap">The decoded image, as stored.</param>
  /// <param name="origin">How the stored image is turned to be shown (EXIF orientation).</param>
  /// <param name="pageSize">The size of the shown page in points; the result has <see cref="RenderLimits.OcrSize"/> of it.</param>
  /// <exception cref="ArgumentNullException"><paramref name="bitmap"/> is null.</exception>
  public static GrayImage Create(SKBitmap bitmap, SKEncodedOrigin origin, PageSize pageSize)
  {
    ArgumentNullException.ThrowIfNull(bitmap);
    (int width, int height) = RenderLimits.OcrSize(pageSize.WidthPoints, pageSize.HeightPoints);
    using (SKImage image = SKImage.FromBitmap(bitmap))
    using (SKBitmap page = new(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)))
    using (SKCanvas canvas = new(page))
    {
      JpegRendition.DrawUpright(canvas, image, origin, width, height);
      canvas.Flush();
      return PageStraightener.FromBitmap(page);
    }
  }
}