using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Rendering;

/// <summary>A barcode the <c>render</c> command read (ING-8), as its manifest lists it.</summary>
/// <param name="SourceIndex">The 0-based page.</param>
/// <param name="Type">The type, as its <see cref="BarcodeType"/> name.</param>
/// <param name="Value">The text it holds.</param>
/// <param name="Corners">X and Y of its top left, top right, bottom right and bottom left corner, as fractions of the page.</param>
public sealed record RenderedBarcode(int SourceIndex, string Type, string Value, IReadOnlyList<double> Corners)
{
  private const int CoordinateCount = 8;

  /// <summary>Lists a barcode for the manifest.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="barcode"/> is null.</exception>
  public static RenderedBarcode From(FoundBarcode barcode)
  {
    ArgumentNullException.ThrowIfNull(barcode);
    BarcodeCorners c = barcode.Corners;
    return new RenderedBarcode(
      barcode.SourceIndex,
      barcode.Type.ToString(),
      barcode.Value,
      [c.TopLeft.X, c.TopLeft.Y, c.TopRight.X, c.TopRight.Y, c.BottomRight.X, c.BottomRight.Y, c.BottomLeft.X, c.BottomLeft.Y]);
  }

  /// <summary>
  /// The barcode, or <c>null</c> when it can't be one: the manifest comes from a process that read an untrusted file.
  /// </summary>
  /// <param name="sourceIndexes">The pages that were asked for.</param>
  /// <param name="types">The types that were asked for.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public FoundBarcode? ToFound(IReadOnlyCollection<int> sourceIndexes, IReadOnlyCollection<BarcodeType> types)
  {
    ArgumentNullException.ThrowIfNull(sourceIndexes);
    ArgumentNullException.ThrowIfNull(types);
    if (!sourceIndexes.Contains(SourceIndex)
      || !BarcodeTypes.TryParse(Type, out BarcodeType type)
      || !types.Contains(type)
      || !PageBarcode.IsValidValue(Value)
      || Corners is not { Count: CoordinateCount })
    {
      return null;
    }

    BarcodeCorners corners = new(
      new BarcodePoint(Corners[0], Corners[1]),
      new BarcodePoint(Corners[2], Corners[3]),
      new BarcodePoint(Corners[4], Corners[5]),
      new BarcodePoint(Corners[6], Corners[7]));
    return corners.IsWithinPage() ? new FoundBarcode(SourceIndex, type, Value, corners) : null;
  }
}