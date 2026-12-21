using SkiaSharp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>Turns a decoded image into a thumbnail or preview: turned upright, flattened onto white, scaled, and encoded as JPEG.</summary>
public static class JpegRendition
{
  /// <summary>Creates the JPEG.</summary>
  /// <param name="image">The decoded image, as stored.</param>
  /// <param name="origin">How the stored image is turned to be shown (EXIF orientation).</param>
  /// <param name="longerSide">The longer side of the result, in pixels.</param>
  /// <param name="quality">The JPEG quality, 1 to 100.</param>
  /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
  public static byte[] Create(SKImage image, SKEncodedOrigin origin, int longerSide, int quality)
  {
    ArgumentNullException.ThrowIfNull(image);

    bool swapped = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
    int shownWidth = swapped ? image.Height : image.Width;
    int shownHeight = swapped ? image.Width : image.Height;
    (int width, int height) = RenderLimits.Fit(shownWidth, shownHeight, longerSide);

    using (SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)))
    {
      SKCanvas canvas = surface.Canvas;
      canvas.Clear(SKColors.White);
      canvas.Scale((float)width / shownWidth, (float)height / shownHeight);
      canvas.Concat(Orientation(origin, image.Width, image.Height));
      using (SKPaint paint = new())
      {
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
      }

      canvas.Flush();
      using (SKImage result = surface.Snapshot())
      using (SKData data = result.Encode(SKEncodedImageFormat.Jpeg, quality))
      {
        return data.ToArray();
      }
    }
  }

  /// <summary>Creates the JPEG from a bitmap.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bitmap"/> is null.</exception>
  public static byte[] Create(SKBitmap bitmap, SKEncodedOrigin origin, int longerSide, int quality)
  {
    ArgumentNullException.ThrowIfNull(bitmap);
    using (SKImage image = SKImage.FromBitmap(bitmap))
    {
      return Create(image, origin, longerSide, quality);
    }
  }

  /// <summary>
  /// The matrix from stored pixel coordinates (<paramref name="width"/> × <paramref name="height"/>) to
  /// shown ones, for EXIF orientation <paramref name="origin"/>.
  /// </summary>
  public static SKMatrix Orientation(SKEncodedOrigin origin, int width, int height)
  {
    float w = width;
    float h = height;
    return origin switch
    {
      SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
      SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
      SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
      SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
      SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
      SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
      SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
      _ => SKMatrix.Identity,
    };
  }
}