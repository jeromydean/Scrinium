using Scrinium.Core.Models;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The corners of a barcode in <see cref="SheetBarcodeResponse"/>, named as the code reads: each an <c>x</c> and <c>y</c> from 0
/// to 1, as a fraction of the width and height of the page as shown, from its top left.
/// </summary>
/// <param name="TopLeft">Where the code starts.</param>
/// <param name="TopRight">The next corner in reading direction.</param>
/// <param name="BottomRight">Opposite <paramref name="TopLeft"/>.</param>
/// <param name="BottomLeft">Below <paramref name="TopLeft"/> as the code reads.</param>
public sealed record BarcodeCornersResponse(BarcodePoint TopLeft, BarcodePoint TopRight, BarcodePoint BottomRight, BarcodePoint BottomLeft);