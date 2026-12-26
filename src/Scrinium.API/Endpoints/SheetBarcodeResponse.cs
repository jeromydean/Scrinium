using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>A barcode in <see cref="SheetTextResponse"/> (ING-8).</summary>
/// <param name="Type">The type, e.g. <c>code128</c> or <c>data_matrix</c> (<see cref="BarcodeTypes.NameOf"/>).</param>
/// <param name="Value">The text it holds.</param>
/// <param name="Corners">Where it is on the page.</param>
public sealed record SheetBarcodeResponse(string Type, string Value, BarcodeCornersResponse Corners)
{
  /// <summary>Makes the response of a stored barcode.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="barcode"/> is null.</exception>
  public static SheetBarcodeResponse From(PageBarcode barcode)
  {
    ArgumentNullException.ThrowIfNull(barcode);
    BarcodeCorners corners = barcode.Corners;
    return new SheetBarcodeResponse(
      BarcodeTypes.NameOf(barcode.Type),
      barcode.Value,
      new BarcodeCornersResponse(corners.TopLeft, corners.TopRight, corners.BottomRight, corners.BottomLeft));
  }
}