using Scrinium.Core.Models;
using ZXing = ZXingCpp;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// A barcode drawn from scratch, as a grid of dark and light modules, for the dev tools and tests (ING-8). Scrinium itself
/// makes no barcodes.
/// </summary>
public sealed class SyntheticBarcode
{
  private readonly bool[] _dark;

  private SyntheticBarcode(BarcodeType type, string value, int columns, int rows, bool[] dark)
  {
    Type = type;
    Value = value;
    Columns = columns;
    Rows = rows;
    _dark = dark;
  }

  /// <summary>The type drawn.</summary>
  public BarcodeType Type { get; }

  /// <summary>What it holds, as it was asked for.</summary>
  public string Value { get; }

  /// <summary>The width in modules, without the light margin a reader needs around it.</summary>
  public int Columns { get; }

  /// <summary>The height in modules; 1 for a 1D code, whose bars can be drawn at any height.</summary>
  public int Rows { get; }

  /// <summary><c>true</c> for the types made of bars.</summary>
  public static bool IsLinear(BarcodeType type) => type is
    BarcodeType.Code128 or BarcodeType.Code39 or BarcodeType.Code93 or BarcodeType.Codabar
    or BarcodeType.Ean13 or BarcodeType.Ean8 or BarcodeType.UpcA or BarcodeType.UpcE
    or BarcodeType.DataBar or BarcodeType.Itf14 or BarcodeType.Itf;

  /// <summary>Draws a barcode.</summary>
  /// <param name="type">The type.</param>
  /// <param name="value">
  /// What it holds, in ASCII and within the type's rules: Codabar with its start and stop letters, EAN and UPC with their
  /// check digit, DataBar as 14 digits.
  /// </param>
  /// <exception cref="ArgumentException">The type can't hold the value.</exception>
  public static SyntheticBarcode Create(BarcodeType type, string value)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(value);
    if (!System.Text.Ascii.IsValid(value))
    {
      throw new ArgumentException("Only ASCII values can be drawn.", nameof(value));
    }

    ZXing.Barcode barcode;
    try
    {
      barcode = new ZXing.Barcode(value, FormatOf(type));
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
      throw new ArgumentException($"A {type} barcode can't hold this value: {ex.Message}", nameof(value), ex);
    }

    using (barcode)
    using (ZXing.WriterOptions options = new() { Scale = 1, AddQuietZones = false })
    using (ZXing.Image image = barcode.ToImage(options))
    {
      byte[] pixels = image.ToArray();
      int rows = IsLinear(type) ? 1 : image.Height;
      bool[] dark = new bool[image.Width * rows];
      for (int i = 0; i < dark.Length; i++)
      {
        dark[i] = pixels[i] < 128;
      }

      return new SyntheticBarcode(type, value, image.Width, rows, dark);
    }
  }

  /// <summary>The dark runs of a row, from left to right: the first column of each and its length.</summary>
  /// <param name="row">The row, from the top.</param>
  /// <exception cref="ArgumentOutOfRangeException">There is no such row.</exception>
  public IEnumerable<(int Column, int Length)> DarkRuns(int row)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(row);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Rows);
    int start = -1;
    for (int column = 0; column <= Columns; column++)
    {
      bool dark = column < Columns && _dark[(row * Columns) + column];
      if (dark && start < 0)
      {
        start = column;
      }
      else if (!dark && start >= 0)
      {
        yield return (start, column - start);
        start = -1;
      }
    }
  }

  private static ZXing.BarcodeFormat FormatOf(BarcodeType type) => type switch
  {
    BarcodeType.Code128 => ZXing.BarcodeFormat.Code128,
    BarcodeType.Code39 => ZXing.BarcodeFormat.Code39,
    BarcodeType.Code93 => ZXing.BarcodeFormat.Code93,
    BarcodeType.Codabar => ZXing.BarcodeFormat.Codabar,
    BarcodeType.Ean13 => ZXing.BarcodeFormat.EAN13,
    BarcodeType.Ean8 => ZXing.BarcodeFormat.EAN8,
    BarcodeType.UpcA => ZXing.BarcodeFormat.UPCA,
    BarcodeType.UpcE => ZXing.BarcodeFormat.UPCE,
    BarcodeType.DataBar => ZXing.BarcodeFormat.DataBarOmni,
    // The library draws ITF14 inside a frame, which its own reader can't read.
    BarcodeType.Itf14 or BarcodeType.Itf => ZXing.BarcodeFormat.ITF,
    BarcodeType.Qr => ZXing.BarcodeFormat.QRCode,
    BarcodeType.MicroQr => ZXing.BarcodeFormat.MicroQRCode,
    BarcodeType.RectangularMicroQr => ZXing.BarcodeFormat.RMQRCode,
    BarcodeType.DataMatrix => ZXing.BarcodeFormat.DataMatrix,
    BarcodeType.Pdf417 => ZXing.BarcodeFormat.PDF417,
    BarcodeType.MicroPdf417 => ZXing.BarcodeFormat.MicroPDF417,
    BarcodeType.Aztec => ZXing.BarcodeFormat.Aztec,
    BarcodeType.MaxiCode => ZXing.BarcodeFormat.MaxiCode,
    _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown barcode type."),
  };
}