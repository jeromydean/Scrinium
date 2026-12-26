using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>One result of the barcode library on a page image, before <see cref="BarcodeResultFilter"/>.</summary>
/// <param name="Type">The type the library reports. It reports UPC-A as EAN-13, and ITF of any length as ITF.</param>
/// <param name="Value">What the code holds.</param>
/// <param name="IsText">Whether the library takes the content for text.</param>
/// <param name="LineCount">How many scan lines crossed the code; 0 for a 2D code.</param>
/// <param name="Corners">Where it is, in pixels of the image that was read.</param>
public sealed record BarcodeResult(BarcodeType Type, string Value, bool IsText, int LineCount, BarcodeCorners Corners);