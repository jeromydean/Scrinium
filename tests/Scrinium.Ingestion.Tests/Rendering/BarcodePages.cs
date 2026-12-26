using System.Globalization;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

/// <summary>Synthetic pages with text and barcodes (ING-8).</summary>
internal static class BarcodePages
{
  /// <summary>The module size used, in points.</summary>
  public const double ModuleSize = 1.2;

  /// <summary>One line of text per row in the upper half of a page, so its tilt can be measured.</summary>
  public static IReadOnlyList<string> Lines { get; } = Enumerable.Range(1, 24)
    .Select(i => string.Create(CultureInfo.InvariantCulture, $"Synthetic line {i} with some words on it, and a few more of them"))
    .ToList();

  /// <summary>A barcode in the lower half of a page.</summary>
  public static SyntheticPdfBarcode Place(BarcodeType type, string value, int page = 0, double left = 80, double bottom = 200) =>
    new(page, SyntheticBarcode.Create(type, value), left, bottom, ModuleSize);

  /// <summary>A PDF of <paramref name="pageCount"/> text pages with these barcodes.</summary>
  public static byte[] Pdf(int pageCount, params SyntheticPdfBarcode[] barcodes) =>
    SyntheticPdf.CreateTextDocument(Enumerable.Repeat(Lines, pageCount).ToList(), null, barcodes);

  /// <summary>The first page of a PDF as it is rendered for reading.</summary>
  public static GrayImage Render(byte[] pdf)
  {
    using (PdfPageRenderer document = PdfPageRenderer.Open(pdf))
    {
      return document.RenderForOcr(0);
    }
  }
}