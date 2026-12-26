using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class SyntheticBarcodeTests
{
  [Fact]
  public void DarkRuns_LinearCode_IsOneRowStartingAndEndingDark()
  {
    SyntheticBarcode barcode = SyntheticBarcode.Create(BarcodeType.Code128, "INV-1");

    List<(int Column, int Length)> runs = [.. barcode.DarkRuns(0)];

    Assert.Equal(1, barcode.Rows);
    Assert.Equal(0, runs[0].Column);
    Assert.Equal(barcode.Columns, runs[^1].Column + runs[^1].Length);
    Assert.Throws<ArgumentOutOfRangeException>(() => barcode.DarkRuns(1).ToList());
  }

  [Fact]
  public void Create_QrCode_IsSquareWithAFinderPatternInTheCorner()
  {
    SyntheticBarcode barcode = SyntheticBarcode.Create(BarcodeType.Qr, "https://example.com");

    Assert.Equal(barcode.Columns, barcode.Rows);
    Assert.Equal((0, 7), barcode.DarkRuns(0).First());
  }

  [Theory]
  [InlineData(BarcodeType.Ean13, "not digits")]
  [InlineData(BarcodeType.Code128, "Grüße")]
  [InlineData(BarcodeType.Qr, " ")]
  public void Create_ValueTheTypeCannotHold_ThrowsArgumentException(BarcodeType type, string value)
  {
    Assert.ThrowsAny<ArgumentException>(() => SyntheticBarcode.Create(type, value));
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(1)]
  public void CreateTextDocument_BarcodeOnAPageTheDocumentDoesNotHave_ThrowsArgumentException(int page)
  {
    SyntheticPdfBarcode barcode = new(page, SyntheticBarcode.Create(BarcodeType.Qr, "1"), 80, 80, 2);

    Assert.Throws<ArgumentException>(() => SyntheticPdf.CreateTextDocument([["One page"]], null, [barcode]));
  }
}