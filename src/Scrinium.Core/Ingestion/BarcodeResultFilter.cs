using System.Text;
using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Turns what the barcode library found on a page into the barcodes that are kept (ING-8): only text, without control
/// characters; an ITF code only when it is a valid ITF-14 (unless any ITF is asked for); UPC codes with the digits printed
/// below them; a 1D code only when enough scan lines agree on it, because lines of text can look like bars; and one result where several overlap, because part of a code can read as a shorter code.
/// </summary>
public static class BarcodeResultFilter
{
  /// <summary>Results closer to each other than this are taken for one code.</summary>
  public const double OverlapMillimeters = 8;

  /// <summary>
  /// The fewest scan lines that must have read a 1D code. A page of plain text gave an EAN-13 number with 2 lines, while a
  /// real code only 1.4 mm high has 7. GS1 DataBar is left out: its stacked forms are read row by row, from few lines.
  /// </summary>
  public const int MinLines = 3;

  private const int Itf14Length = 14;

  /// <summary>Returns the barcodes to keep, from the top of the image to the bottom.</summary>
  /// <param name="results">What the library found.</param>
  /// <param name="types">The types asked for.</param>
  /// <param name="pixelsPerMillimeter">The resolution of the image that was read.</param>
  /// <exception cref="ArgumentNullException"><paramref name="results"/> or <paramref name="types"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pixelsPerMillimeter"/> is not positive.</exception>
  public static IReadOnlyList<BarcodeResult> Apply(IEnumerable<BarcodeResult> results, IReadOnlyCollection<BarcodeType> types, double pixelsPerMillimeter)
  {
    ArgumentNullException.ThrowIfNull(results);
    ArgumentNullException.ThrowIfNull(types);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelsPerMillimeter);

    double distance = OverlapMillimeters * pixelsPerMillimeter;
    List<BarcodeResult> kept = [];
    foreach (BarcodeResult result in results
      .Select(r => Normalize(r, types))
      .OfType<BarcodeResult>()
      .OrderByDescending(r => r.LineCount)
      .ThenByDescending(r => Area(r.Corners)))
    {
      if (!kept.Exists(k => Gap(k.Corners, result.Corners) <= distance))
      {
        kept.Add(result);
      }
    }

    return kept.OrderBy(r => r.Corners.Top).ThenBy(r => r.Corners.Left).ToList();
  }

  // The result with the type and value to store, or null when it isn't kept.
  private static BarcodeResult? Normalize(BarcodeResult result, IReadOnlyCollection<BarcodeType> types)
  {
    if (!result.IsText || (NeedsLines(result.Type) && result.LineCount < MinLines))
    {
      return null;
    }

    string value = Clean(result.Value);
    BarcodeType type = result.Type;
    switch (type)
    {
      case BarcodeType.Ean13 when types.Contains(BarcodeType.UpcA) && UpcDigits.TryGetUpcA(value, out string? upcA):
        type = BarcodeType.UpcA;
        value = upcA;
        break;
      case BarcodeType.UpcE when UpcDigits.TryGetUpcE(value, out string? upcE):
        value = upcE;
        break;
      case BarcodeType.Itf or BarcodeType.Itf14:
        type = types.Contains(BarcodeType.Itf14) && IsItf14(value) ? BarcodeType.Itf14 : BarcodeType.Itf;
        break;
      default:
        break;
    }

    return types.Contains(type) && PageBarcode.IsValidValue(value) ? result with { Type = type, Value = value } : null;
  }

  // Control characters and halves of surrogate pairs can't be stored; outer spaces would get in the way of a search.
  private static string Clean(string value)
  {
    StringBuilder clean = new(value.Length);
    foreach (Rune rune in value.EnumerateRunes())
    {
      if (!Rune.IsControl(rune) && rune != Rune.ReplacementChar)
      {
        clean.Append(rune);
      }
    }

    return clean.ToString().Trim();
  }

  private static bool NeedsLines(BarcodeType type) => type is
    BarcodeType.Code128 or BarcodeType.Code39 or BarcodeType.Code93 or BarcodeType.Codabar
    or BarcodeType.Ean13 or BarcodeType.Ean8 or BarcodeType.UpcA or BarcodeType.UpcE
    or BarcodeType.Itf14 or BarcodeType.Itf;

  private static bool IsItf14(string value) => value.Length == Itf14Length && Gs1CheckDigit.IsValid(value);

  private static double Area(BarcodeCorners corners) => (corners.Right - corners.Left) * (corners.Bottom - corners.Top);

  // The distance between the upright boxes around two codes; 0 when they overlap.
  private static double Gap(BarcodeCorners first, BarcodeCorners second)
  {
    double x = Math.Max(0, Math.Max(first.Left, second.Left) - Math.Min(first.Right, second.Right));
    double y = Math.Max(0, Math.Max(first.Top, second.Top) - Math.Min(first.Bottom, second.Bottom));
    return Math.Sqrt((x * x) + (y * y));
  }
}