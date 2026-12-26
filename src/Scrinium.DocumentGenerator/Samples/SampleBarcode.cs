using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The barcode a sample document carries (ING-8): about every third background document that is a PDF or a scan gets one,
/// in the free strip at the bottom right of a page. The value is synthetic, like everything in the set.
/// </summary>
/// <param name="Type">The type.</param>
/// <param name="Value">What it holds; not printed next to it.</param>
/// <param name="Page">The page it is on, from 1.</param>
public sealed record SampleBarcode(BarcodeType Type, string Value, int Page)
{
  /// <summary>The share of the documents that can carry a barcode that get one.</summary>
  public const double Share = 0.3;

  /// <summary>What the values of tracking labels start with.</summary>
  public const string TrackingPrefix = "TRK";

  // The strip between the last text line and the footer, and the right margin of the text, in points.
  private const double StripBottom = 50;
  private const double RightEdge = 539;

  // Three pixels at the scans' 300 DPI, so bars stay sharp.
  private const double LineModule = 0.72;
  private const double LineHeight = 36;
  private const double MatrixModule = 1.44;

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  /// <summary>Draws whether document <paramref name="number"/> gets a barcode, and which; <c>null</c> for none.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="number">The document's number.</param>
  /// <param name="reference">The document's reference number.</param>
  /// <param name="pages">How many pages it has.</param>
  public static SampleBarcode? For(int seed, int number, string reference, int pages)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(reference);
    ArgumentOutOfRangeException.ThrowIfLessThan(pages, 1);
    SampleFaker faker = new(seed, number, SampleFaker.BarcodePurpose);
    if (!faker.Chance(Share))
    {
      return null;
    }

    // Mostly a cover-page label; now and then on another page.
    int page = faker.Chance(0.75) ? 1 : faker.Between(1, pages);
    (BarcodeType type, string value) = faker.Between(1, 100) switch
    {
      <= 35 => (BarcodeType.Code128, reference),
      <= 55 => (BarcodeType.Code128, TrackingPrefix + Digits(faker, 12)),
      <= 75 => (BarcodeType.Qr, "https://example.com/documents/" + reference),
      <= 82 => (BarcodeType.Code39, reference),
      <= 89 => (BarcodeType.DataMatrix, "LOT-" + Digits(faker, 8)),
      // GS1 keeps numbers starting with 2 for use inside a company, so these are nobody's product.
      <= 95 => (BarcodeType.Ean13, WithCheckDigit("2" + Digits(faker, 11))),
      _ => (BarcodeType.Itf14, WithCheckDigit("12" + Digits(faker, 11))),
    };
    return new SampleBarcode(type, value, page);
  }

  /// <summary>The barcode at its place on the page.</summary>
  public SyntheticPdfBarcode Place()
  {
    SyntheticBarcode barcode = SyntheticBarcode.Create(Type, Value);
    double module = SyntheticBarcode.IsLinear(Type) ? LineModule : MatrixModule;
    return new SyntheticPdfBarcode(Page - 1, barcode, RightEdge - (barcode.Columns * module), StripBottom, module, LineHeight);
  }

  private static string Digits(SampleFaker faker, int count) =>
    string.Concat(Enumerable.Range(0, count).Select(_ => faker.Between(0, 9).ToString(Invariant)));

  private static string WithCheckDigit(string digits) => digits + Gs1CheckDigit.For(digits);
}