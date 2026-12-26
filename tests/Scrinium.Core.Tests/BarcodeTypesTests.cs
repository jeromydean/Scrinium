using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class BarcodeTypesTests
{
  [Fact]
  public void Default_LeavesOutTheTypesThatMisread()
  {
    Assert.Equal([BarcodeType.Itf, BarcodeType.MaxiCode], BarcodeTypes.All.Except(BarcodeTypes.Default));
  }

  [Theory]
  [InlineData(BarcodeType.Code128, "code128")]
  [InlineData(BarcodeType.UpcA, "upc_a")]
  [InlineData(BarcodeType.DataMatrix, "data_matrix")]
  [InlineData(BarcodeType.RectangularMicroQr, "rectangular_micro_qr")]
  public void NameOf_Type_ReturnsItsApiName(BarcodeType type, string expected)
  {
    Assert.Equal(expected, BarcodeTypes.NameOf(type));
  }

  [Fact]
  public void NameOf_UnknownType_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeTypes.NameOf((BarcodeType)999));
  }

  [Theory]
  [InlineData("datamatrix", true)]
  [InlineData(" Qr ", true)]
  [InlineData("QRCode", false)]
  [InlineData("3", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void TryParse_Name_AcceptsKnownNamesOnly(string? name, bool expected)
  {
    Assert.Equal(expected, BarcodeTypes.TryParse(name, out _));
  }
}