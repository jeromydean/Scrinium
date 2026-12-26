namespace Scrinium.Ingestion.Rendering;

/// <summary>A barcode on a page of <see cref="SyntheticPdf.CreateTextDocument"/> (ING-8). Its value is not printed as text.</summary>
/// <param name="PageIndex">The 0-based page.</param>
/// <param name="Barcode">The barcode.</param>
/// <param name="Left">The distance of its left edge from the left edge of the page, in points.</param>
/// <param name="Bottom">The distance of its lower edge from the lower edge of the page, in points.</param>
/// <param name="ModuleSize">The width of one module in points. The smallest that reads well at 300 DPI is about 0.7.</param>
/// <param name="BarHeight">The height of a 1D code's bars in points; not used for a 2D code.</param>
public sealed record SyntheticPdfBarcode(int PageIndex, SyntheticBarcode Barcode, double Left, double Bottom, double ModuleSize, double BarHeight = 36)
{
  /// <summary>The width in points.</summary>
  public double Width => Barcode.Columns * ModuleSize;

  /// <summary>The height in points.</summary>
  public double Height => SyntheticBarcode.IsLinear(Barcode.Type) ? BarHeight : Barcode.Rows * ModuleSize;
}