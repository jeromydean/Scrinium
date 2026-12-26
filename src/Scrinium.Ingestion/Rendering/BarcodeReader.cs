using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using ZXing = ZXingCpp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Reads the barcodes on pages with ZXingCpp (ING-8). It is native code on untrusted files, so it runs only in the
/// <c>render</c> child process. A page is read at the size OCR reads it; one that is tilted is turned upright first,
/// because the long 1D codes are only found on nearly level lines.
/// </summary>
public static class BarcodeReader
{
  /// <summary>A page tilted less than this is read as it is.</summary>
  public const double MinTiltDegrees = 5;

  private static readonly Dictionary<BarcodeType, ZXing.BarcodeFormat> Formats = new()
  {
    [BarcodeType.Code128] = ZXing.BarcodeFormat.Code128,
    [BarcodeType.Code39] = ZXing.BarcodeFormat.Code39,
    [BarcodeType.Code93] = ZXing.BarcodeFormat.Code93,
    [BarcodeType.Codabar] = ZXing.BarcodeFormat.Codabar,
    [BarcodeType.Ean13] = ZXing.BarcodeFormat.EAN13,
    [BarcodeType.Ean8] = ZXing.BarcodeFormat.EAN8,
    [BarcodeType.UpcA] = ZXing.BarcodeFormat.UPCA,
    [BarcodeType.UpcE] = ZXing.BarcodeFormat.UPCE,
    [BarcodeType.DataBar] = ZXing.BarcodeFormat.DataBar,
    // The library's ITF14 also returns ITF codes of other lengths; BarcodeResultFilter tells them apart.
    [BarcodeType.Itf14] = ZXing.BarcodeFormat.ITF,
    [BarcodeType.Itf] = ZXing.BarcodeFormat.ITF,
    [BarcodeType.Qr] = ZXing.BarcodeFormat.QRCode,
    [BarcodeType.MicroQr] = ZXing.BarcodeFormat.MicroQRCode,
    [BarcodeType.RectangularMicroQr] = ZXing.BarcodeFormat.RMQRCode,
    [BarcodeType.DataMatrix] = ZXing.BarcodeFormat.DataMatrix,
    [BarcodeType.Pdf417] = ZXing.BarcodeFormat.PDF417,
    [BarcodeType.MicroPdf417] = ZXing.BarcodeFormat.MicroPDF417,
    [BarcodeType.Aztec] = ZXing.BarcodeFormat.Aztec,
    [BarcodeType.MaxiCode] = ZXing.BarcodeFormat.MaxiCode,
  };

  /// <summary>Reads the barcodes on some pages of a file.</summary>
  /// <param name="source">The file's bytes.</param>
  /// <param name="sourceIndexes">The 0-based pages; pages past the end of the file are skipped.</param>
  /// <param name="types">The types to read.</param>
  /// <returns>The manifest, not yet saved.</returns>
  /// <exception cref="IngestionRejectedException">The file can't be opened or a page can't be rendered.</exception>
  public static RenderManifest Run(byte[] source, IReadOnlyList<int> sourceIndexes, IReadOnlyCollection<BarcodeType> types)
  {
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(sourceIndexes);
    ArgumentNullException.ThrowIfNull(types);

    using (IPageSource document = DocumentRenderer.Open(source))
    {
      List<RenderedBarcode> found = [];
      foreach (int index in sourceIndexes.Where(i => i < document.PageCount))
      {
        GrayImage page = document.RenderForOcr(index);
        double pixelsPerMillimeter = document.SizeOf(index).PixelsPerMillimeter(page);
        found.AddRange(ReadPage(page, pixelsPerMillimeter, types).Select(b => RenderedBarcode.From(new FoundBarcode(index, b.Type, b.Value, b.Corners))));
      }

      return new RenderManifest(RenderManifest.Rendered, null, document.PageCount, [], Barcodes: found);
    }
  }

  /// <summary>Reads the barcodes on one page.</summary>
  /// <param name="page">The page as shown, on white.</param>
  /// <param name="pixelsPerMillimeter">The page image's resolution.</param>
  /// <param name="types">The types to read.</param>
  /// <returns>The barcodes, with corners as fractions of <paramref name="page"/>.</returns>
  public static IReadOnlyList<BarcodeResult> ReadPage(GrayImage page, double pixelsPerMillimeter, IReadOnlyCollection<BarcodeType> types)
  {
    ArgumentNullException.ThrowIfNull(page);
    ArgumentNullException.ThrowIfNull(types);

    (double degrees, double sharpness) = SkewEstimator.Measure(page);
    bool turned = Math.Abs(degrees) >= MinTiltDegrees && sharpness >= PageStraightener.MinSharpness;
    GrayImage image = turned ? PageStraightener.Rotate(page, degrees) : page;
    return BarcodeResultFilter.Apply(Read(image, types), types, pixelsPerMillimeter)
      .Select(r => r with { Corners = r.Corners.Map(p => ToPageFraction(turned ? TurnBack(p, image, page, degrees) : p, page)) })
      .ToList();
  }

  private static List<BarcodeResult> Read(GrayImage image, IReadOnlyCollection<BarcodeType> types)
  {
    ZXing.BarcodeFormat[] formats = types.Select(t => Formats[t]).Distinct().ToArray();
    List<BarcodeResult> results = [];
    // Plain text: the other mode puts parentheses around the parts of a GS1 code, and those are operators in the search box.
    using (ZXing.BarcodeReader reader = new() { Formats = new ZXing.BarcodeFormats(formats), TextMode = ZXing.TextMode.Plain })
    {
      foreach (ZXing.Barcode barcode in reader.Read(image.Pixels, image.Width, image.Height, ZXing.ImageFormat.Lum, 0, 0))
      {
        using (barcode)
        {
          if (barcode.IsValid && TypeOf(barcode) is { } type)
          {
            results.Add(new BarcodeResult(type, barcode.Text, IsText(barcode.ContentType), barcode.LineCount, CornersOf(barcode.Position)));
          }
        }
      }
    }

    return results;
  }

  // The exact format, or else its family: the library reports e.g. "QR Code Model 2" and "DataBar Expanded".
  private static BarcodeType? TypeOf(ZXing.Barcode barcode)
  {
    foreach (ZXing.BarcodeFormat format in (ZXing.BarcodeFormat[])[barcode.Format, barcode.Symbology])
    {
      foreach ((BarcodeType type, ZXing.BarcodeFormat known) in Formats)
      {
        if (known == format)
        {
          return type;
        }
      }
    }

    return null;
  }

  // GS1 and ISO 15434 are text with a prescribed structure.
  private static bool IsText(ZXing.ContentType content) =>
    content is ZXing.ContentType.Text or ZXing.ContentType.GS1 or ZXing.ContentType.ISO15434;

  private static BarcodeCorners CornersOf(ZXing.Position position) => new(
    new BarcodePoint(position.TopLeft.X, position.TopLeft.Y),
    new BarcodePoint(position.TopRight.X, position.TopRight.Y),
    new BarcodePoint(position.BottomRight.X, position.BottomRight.Y),
    new BarcodePoint(position.BottomLeft.X, position.BottomLeft.Y));

  // The reverse of PageStraightener.Rotate: from the turned image, around both centers, to the page.
  private static BarcodePoint TurnBack(BarcodePoint point, GrayImage turned, GrayImage page, double degrees)
  {
    (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
    double x = point.X - (turned.Width / 2.0);
    double y = point.Y - (turned.Height / 2.0);
    return new BarcodePoint((x * cos) + (y * sin) + (page.Width / 2.0), (y * cos) - (x * sin) + (page.Height / 2.0));
  }

  // A code cut off by the edge can reach past it by a pixel or two.
  private static BarcodePoint ToPageFraction(BarcodePoint point, GrayImage page) =>
    new(Math.Clamp(point.X / page.Width, 0, 1), Math.Clamp(point.Y / page.Height, 0, 1));
}