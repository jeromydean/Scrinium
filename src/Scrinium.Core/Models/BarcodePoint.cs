namespace Scrinium.Core.Models;

/// <summary>A point on a page, measured from its top left corner.</summary>
/// <param name="X">The distance from the left edge.</param>
/// <param name="Y">The distance from the top edge.</param>
public readonly record struct BarcodePoint(double X, double Y);