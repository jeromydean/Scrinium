using System.Globalization;
using Scrinium.Core.Ingestion;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// The sizes of renditions and the limits on what is rendered, in one place. A file over a limit is
/// rejected (<see cref="IngestionRejectedException"/>) with a message for the uploader; each limit
/// has its own message.
/// </summary>
public static class RenderLimits
{
  /// <summary>The most pages (PDF) or frames (TIFF) a file may have.</summary>
  public const int MaxPages = 2_000;

  /// <summary>The most pixels one image frame may have.</summary>
  public const long MaxPixels = 150_000_000;

  /// <summary>The longest side one image frame may have, in pixels.</summary>
  public const int MaxSide = 30_000;

  /// <summary>The thumbnail's longer side in pixels: sharp at twice the 150 px the strip shows.</summary>
  public const int ThumbnailSide = 320;

  /// <summary>The thumbnail's JPEG quality.</summary>
  public const int ThumbnailQuality = 80;

  /// <summary>The preview's longer side in pixels.</summary>
  public const int PreviewSide = 1600;

  /// <summary>The preview's JPEG quality.</summary>
  public const int PreviewQuality = 85;

  /// <summary>The resolution assumed for an image that records none.</summary>
  public const double DefaultDpi = 96;

  /// <summary>The resolution a page is rendered at for OCR (ING-10), the same as Tika's <c>ocr</c> preset.</summary>
  public const double OcrDpi = 300;

  /// <summary>
  /// The most pixels a page is rendered at for OCR; a larger page gets a lower resolution. Letter has 8 million at
  /// <see cref="OcrDpi"/>, A3 has 17 million; a phone photo without a recorded resolution would have over 100 million.
  /// </summary>
  public const long MaxOcrPixels = 25_000_000;

  /// <summary>The extension of thumbnails and previews (both JPEG).</summary>
  public const string ImageExtension = ".jpg";

  /// <summary>Shown when the file is none of the formats the renderer reads.</summary>
  public const string UnknownFormatMessage = "The file is not a PDF, TIFF, JPEG or PNG file.";

  /// <summary>Shown when a PDF can't be read.</summary>
  public const string DamagedPdfMessage = "The PDF file is damaged and can't be read.";

  /// <summary>Shown when a file ends early.</summary>
  public const string TruncatedMessage = "The file is incomplete: it ends early, perhaps cut off during the upload.";

  /// <summary>Shown when a PDF needs a password to open.</summary>
  public const string PasswordProtectedMessage = "The PDF file is password-protected. Remove the password and upload it again.";

  /// <summary>Shown when a JPEG or PNG image can't be read.</summary>
  public const string DamagedImageMessage = "The image file is damaged and can't be read.";

  /// <summary>Shown when a TIFF image can't be read.</summary>
  public const string DamagedTiffMessage = "The TIFF file is damaged and can't be read.";

  /// <summary>Shown when the file has no pages.</summary>
  public const string NoPagesMessage = "The file has no pages.";

  /// <summary>Rejects a file with more than <see cref="MaxPages"/> pages or frames, or none.</summary>
  /// <exception cref="IngestionRejectedException">The count is over the limit or 0.</exception>
  public static void CheckPageCount(int pageCount)
  {
    if (pageCount < 1)
    {
      throw new IngestionRejectedException(NoPagesMessage);
    }

    if (pageCount > MaxPages)
    {
      throw new IngestionRejectedException(string.Format(
        CultureInfo.InvariantCulture,
        "The file has {0:N0} pages; at most {1:N0} are allowed.",
        pageCount,
        MaxPages));
    }
  }

  /// <summary>Rejects an image frame that is empty, too large in pixels or too long on a side.</summary>
  /// <exception cref="IngestionRejectedException">The frame is over a limit, or has no pixels.</exception>
  public static void CheckFrame(int width, int height)
  {
    if (width < 1 || height < 1)
    {
      throw new IngestionRejectedException(DamagedImageMessage);
    }

    if (Math.Max(width, height) > MaxSide)
    {
      throw new IngestionRejectedException(string.Format(
        CultureInfo.InvariantCulture,
        "An image is {0:N0} × {1:N0} pixels; no side may be longer than {2:N0} pixels.",
        width,
        height,
        MaxSide));
    }

    if ((long)width * height > MaxPixels)
    {
      throw new IngestionRejectedException(string.Format(
        CultureInfo.InvariantCulture,
        "An image is {0:N0} × {1:N0} pixels; at most {2:N0} million pixels are allowed.",
        width,
        height,
        MaxPixels / 1_000_000));
    }
  }

  /// <summary>
  /// The size that fits <paramref name="width"/> × <paramref name="height"/> into a square of
  /// <paramref name="longerSide"/>, keeping the aspect ratio; neither side is below 1.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException">An argument is below 1.</exception>
  public static (int Width, int Height) Fit(double width, double height, int longerSide)
  {
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(width, 0);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(height, 0);
    ArgumentOutOfRangeException.ThrowIfLessThan(longerSide, 1);

    return width >= height
      ? (longerSide, Math.Max(1, (int)Math.Round(longerSide * height / width)))
      : (Math.Max(1, (int)Math.Round(longerSide * width / height)), longerSide);
  }

  /// <summary>The pixels to render a page of this many points at for OCR: <see cref="OcrDpi"/>, or fewer to stay within <see cref="MaxOcrPixels"/>.</summary>
  /// <exception cref="ArgumentOutOfRangeException">A side is not positive.</exception>
  public static (int Width, int Height) OcrSize(double widthPoints, double heightPoints)
  {
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(widthPoints, 0);
    ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(heightPoints, 0);

    double scale = Math.Min(OcrDpi / 72, Math.Sqrt(MaxOcrPixels / (widthPoints * heightPoints)));
    return (Math.Max(1, (int)(widthPoints * scale)), Math.Max(1, (int)(heightPoints * scale)));
  }

  /// <summary>The size of a page in points for <paramref name="pixels"/> at <paramref name="dpi"/> (or <see cref="DefaultDpi"/> when unknown).</summary>
  public static double ToPoints(int pixels, double? dpi)
  {
    double resolution = dpi is > 1 and < 100_000 ? dpi.Value : DefaultDpi;
    return pixels * 72.0 / resolution;
  }
}