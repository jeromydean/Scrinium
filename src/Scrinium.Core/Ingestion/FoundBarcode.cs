using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>A barcode read from a page of a file (ING-8), not stored yet.</summary>
/// <param name="SourceIndex">The 0-based page it is on.</param>
/// <param name="Type">What kind of barcode it is.</param>
/// <param name="Value">The text it holds; valid for <see cref="PageBarcode.IsValidValue"/>.</param>
/// <param name="Corners">Where it is, as fractions (0 to 1) of the page as shown.</param>
public sealed record FoundBarcode(int SourceIndex, BarcodeType Type, string Value, BarcodeCorners Corners);