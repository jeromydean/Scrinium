using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class PageBarcodeTests
{
  private static readonly Identity FileId = Identity.FromGuid(Guid.NewGuid());
  private static readonly BarcodeCorners Corners = new(new(0.1, 0.2), new(0.5, 0.2), new(0.5, 0.3), new(0.1, 0.3));

  [Fact]
  public void Create_ValidBarcode_KeepsItsValues()
  {
    PageBarcode barcode = PageBarcode.Create(FileId, 2, 1, BarcodeType.Qr, "https://example.com/a", Corners);

    Assert.Equal((FileId, 2, 1, BarcodeType.Qr, "https://example.com/a"), (barcode.SourceFileId, barcode.SourceIndex, barcode.Ordinal, barcode.Type, barcode.Value));
    Assert.Equal(Corners, barcode.Corners);
  }

  [Theory]
  [InlineData("")]
  [InlineData("  ")]
  [InlineData("A\0B")]
  public void Create_InvalidValue_ThrowsWithoutNamingTheValue(string value)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => PageBarcode.Create(FileId, 0, 0, BarcodeType.Qr, value, Corners));

    Assert.DoesNotContain("A\0B", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Create_ValueOverTheLimit_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => PageBarcode.Create(FileId, 0, 0, BarcodeType.Qr, new string('1', PageBarcode.MaxValueLength + 1), Corners));
  }

  [Theory]
  [InlineData(-0.01)]
  [InlineData(1.01)]
  [InlineData(double.NaN)]
  public void Create_CornerOutsideThePage_ThrowsArgumentOutOfRangeException(double x)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PageBarcode.Create(FileId, 0, 0, BarcodeType.Qr, "A", Corners with { BottomLeft = new(x, 0.5) }));
  }

  [Theory]
  [InlineData(-1, 0, BarcodeType.Qr)]
  [InlineData(0, -1, BarcodeType.Qr)]
  [InlineData(0, 0, (BarcodeType)999)]
  public void Create_InvalidIndexOrType_ThrowsArgumentOutOfRangeException(int sourceIndex, int ordinal, BarcodeType type)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PageBarcode.Create(FileId, sourceIndex, ordinal, type, "A", Corners));
  }
}