using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A barcode found on one page of a source file (ING-8). Keyed by the page (<see cref="SourceFileId"/>,
/// <see cref="SourceIndex"/>) like <see cref="PageText"/>, not by a sheet, so moving, promoting or reordering a sheet never
/// touches it. The same value in two places on a page is two barcodes.
/// </summary>
public sealed class PageBarcode
{
  /// <summary>The longest value; the densest code that is read holds about 7,000 digits.</summary>
  public const int MaxValueLength = 8_000;

  private PageBarcode() { }

  /// <summary>The source file the page belongs to.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based page or frame index within the source file.</summary>
  public int SourceIndex { get; private set; }

  /// <summary>The barcode's place among the page's barcodes, from 0.</summary>
  public int Ordinal { get; private set; }

  /// <summary>What kind of barcode it is.</summary>
  public BarcodeType Type { get; private set; }

  /// <summary>The text it holds, without control characters; never blank.</summary>
  public string Value { get; private set; } = default!;

  /// <summary>The X of <see cref="BarcodeCorners.TopLeft"/>.</summary>
  public double TopLeftX { get; private set; }

  /// <summary>The Y of <see cref="BarcodeCorners.TopLeft"/>.</summary>
  public double TopLeftY { get; private set; }

  /// <summary>The X of <see cref="BarcodeCorners.TopRight"/>.</summary>
  public double TopRightX { get; private set; }

  /// <summary>The Y of <see cref="BarcodeCorners.TopRight"/>.</summary>
  public double TopRightY { get; private set; }

  /// <summary>The X of <see cref="BarcodeCorners.BottomRight"/>.</summary>
  public double BottomRightX { get; private set; }

  /// <summary>The Y of <see cref="BarcodeCorners.BottomRight"/>.</summary>
  public double BottomRightY { get; private set; }

  /// <summary>The X of <see cref="BarcodeCorners.BottomLeft"/>.</summary>
  public double BottomLeftX { get; private set; }

  /// <summary>The Y of <see cref="BarcodeCorners.BottomLeft"/>.</summary>
  public double BottomLeftY { get; private set; }

  /// <summary>Where the barcode is, as fractions (0 to 1) of the width and height of the page as shown.</summary>
  public BarcodeCorners Corners => new(
    new BarcodePoint(TopLeftX, TopLeftY),
    new BarcodePoint(TopRightX, TopRightY),
    new BarcodePoint(BottomRightX, BottomRightY),
    new BarcodePoint(BottomLeftX, BottomLeftY));

  /// <summary>Creates a barcode of one page.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/>, <paramref name="value"/> or <paramref name="corners"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">An index is negative, <paramref name="type"/> is unknown, or a corner is outside the page.</exception>
  /// <exception cref="ArgumentException"><paramref name="value"/> breaks <see cref="IsValidValue"/>.</exception>
  public static PageBarcode Create(Identity sourceFileId, int sourceIndex, int ordinal, BarcodeType type, string value, BarcodeCorners corners)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
    ArgumentNullException.ThrowIfNull(value);
    ArgumentNullException.ThrowIfNull(corners);
    if (!Enum.IsDefined(type))
    {
      throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown barcode type.");
    }

    // The message leaves the value out: it may hold a person's number.
    if (!IsValidValue(value))
    {
      throw new ArgumentException($"A barcode's value must be 1 to {MaxValueLength} characters, not blank and without control characters.", nameof(value));
    }

    if (!corners.IsWithinPage())
    {
      throw new ArgumentOutOfRangeException(nameof(corners), corners, "A barcode's corners must be within the page.");
    }

    return new PageBarcode
    {
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      Ordinal = ordinal,
      Type = type,
      Value = value,
      TopLeftX = corners.TopLeft.X,
      TopLeftY = corners.TopLeft.Y,
      TopRightX = corners.TopRight.X,
      TopRightY = corners.TopRight.Y,
      BottomRightX = corners.BottomRight.X,
      BottomRightY = corners.BottomRight.Y,
      BottomLeftX = corners.BottomLeft.X,
      BottomLeftY = corners.BottomLeft.Y,
    };
  }

  /// <summary><c>true</c> when <paramref name="value"/> can be stored: not blank, not too long, and without control characters.</summary>
  public static bool IsValidValue(string? value) =>
    !string.IsNullOrWhiteSpace(value) && value.Length <= MaxValueLength && !value.Any(char.IsControl);
}