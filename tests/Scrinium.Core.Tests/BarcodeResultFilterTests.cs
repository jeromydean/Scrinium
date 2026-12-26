using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class BarcodeResultFilterTests
{
  // 10 pixels are one millimeter, so 8 mm are 80 pixels.
  private const double PixelsPerMillimeter = 10;
  private static readonly BarcodeType[] WithAnyItf = [.. BarcodeTypes.Default, BarcodeType.Itf];

  [Fact]
  public void Apply_NoResults_ReturnsNone()
  {
    Assert.Empty(Apply());
  }

  [Fact]
  public void Apply_OneResult_KeepsIt()
  {
    BarcodeResult result = Result("INV-2736");

    Assert.Equal([result], Apply(result));
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void Apply_FragmentBesideItsWholeCode_KeepsTheOneWithMostLines(bool fragmentFirst)
  {
    BarcodeResult whole = Result("INV-2736-000", lines: 40, left: 0, width: 400);
    BarcodeResult fragment = Result("736", lines: 6, left: 450, width: 500);

    Assert.Equal([whole], fragmentFirst ? Apply(fragment, whole) : Apply(whole, fragment));
  }

  [Theory]
  [InlineData(BarcodeType.Ean13, "8089731788878", 2, false)]
  [InlineData(BarcodeType.Ean13, "8089731788878", 3, true)]
  [InlineData(BarcodeType.Code128, "INV-1", 2, false)]
  [InlineData(BarcodeType.DataBar, "0112345678901231", 1, true)]
  [InlineData(BarcodeType.Qr, "INV-1", 0, true)]
  public void Apply_FewScanLines_DropsA1DCodeThatTextCanImitate(BarcodeType type, string value, int lines, bool kept)
  {
    Assert.Equal(kept, Apply(Result(value, type, lines)).Count == 1);
  }

  [Fact]
  public void Apply_OverlappingWithEqualLines_KeepsTheLargest()
  {
    BarcodeResult small = Result("SMALL", BarcodeType.DataMatrix, lines: 0, width: 50);
    BarcodeResult large = Result("LARGE", BarcodeType.Qr, lines: 0, width: 200);

    Assert.Equal([large], Apply(small, large));
  }

  [Theory]
  [InlineData(180, 1)]
  [InlineData(181, 2)]
  public void Apply_CodesBesideEachOther_KeepsBothBeyondEightMillimeters(double secondLeft, int expected)
  {
    Assert.Equal(expected, Apply(Result("ONE", left: 0, width: 100), Result("TWO", left: secondLeft, width: 100)).Count);
  }

  [Fact]
  public void Apply_SameCodeInTwoPlaces_KeepsBothFromTopToBottom()
  {
    BarcodeResult lower = Result("SAME", top: 900);
    BarcodeResult upper = Result("SAME", top: 100);

    Assert.Equal([upper, lower], Apply(lower, upper));
  }

  [Theory]
  [InlineData("A\u001DB\tC\0", "ABC")]
  [InlineData("  INV 1 ", "INV 1")]
  [InlineData("A\uD800B", "AB")]
  public void Apply_ValueWithCharactersThatCannotBeStored_RemovesThem(string value, string expected)
  {
    Assert.Equal(expected, Assert.Single(Apply(Result(value))).Value);
  }

  [Theory]
  [InlineData("\u001D\0")]
  [InlineData("   ")]
  [InlineData("")]
  public void Apply_NothingLeftOfTheValue_DropsIt(string value)
  {
    Assert.Empty(Apply(Result(value)));
  }

  [Fact]
  public void Apply_BinaryContent_DropsItAndKeepsTheCodeBesideIt()
  {
    BarcodeResult binary = Result("xyz", lines: 90) with { IsText = false };
    BarcodeResult text = Result("TEXT", left: 20);

    Assert.Equal([text], Apply(binary, text));
  }

  [Theory]
  [InlineData("10012345678902", BarcodeType.Itf14)]
  [InlineData("10012345678903", null)]
  [InlineData("0012345678", null)]
  public void Apply_ItfByDefault_KeepsOnlyAValidItf14(string value, BarcodeType? expected)
  {
    Assert.Equal(expected, Apply(Result(value, BarcodeType.Itf)).SingleOrDefault()?.Type);
  }

  [Theory]
  [InlineData("10012345678902", BarcodeType.Itf14)]
  [InlineData("10012345678903", BarcodeType.Itf)]
  [InlineData("0012345678", BarcodeType.Itf)]
  public void Apply_ItfOfAnyLengthTurnedOn_KeepsEveryItf(string value, BarcodeType expected)
  {
    BarcodeResult kept = Assert.Single(BarcodeResultFilter.Apply([Result(value, BarcodeType.Itf)], WithAnyItf, PixelsPerMillimeter));

    Assert.Equal((expected, value), (kept.Type, kept.Value));
  }

  [Theory]
  [InlineData("0042100005264", BarcodeType.UpcA, "042100005264")]
  [InlineData("2000000000015", BarcodeType.Ean13, "2000000000015")]
  public void Apply_Ean13Result_ReturnsUpcAWithItsPrintedDigits(string value, BarcodeType expectedType, string expectedValue)
  {
    BarcodeResult kept = Assert.Single(Apply(Result(value, BarcodeType.Ean13)));

    Assert.Equal((expectedType, expectedValue), (kept.Type, kept.Value));
  }

  [Fact]
  public void Apply_UpcAWithOnlyEan13AskedFor_KeepsTheThirteenDigits()
  {
    BarcodeResult kept = Assert.Single(BarcodeResultFilter.Apply([Result("0042100005264", BarcodeType.Ean13)], [BarcodeType.Ean13], PixelsPerMillimeter));

    Assert.Equal((BarcodeType.Ean13, "0042100005264"), (kept.Type, kept.Value));
  }

  [Fact]
  public void Apply_UpcEResult_ReturnsItsPrintedDigits()
  {
    Assert.Equal("04252614", Assert.Single(Apply(Result("0042100005264", BarcodeType.UpcE))).Value);
  }

  [Fact]
  public void Apply_TypeNotAskedFor_DropsIt()
  {
    Assert.Empty(BarcodeResultFilter.Apply([Result("INV-1")], [BarcodeType.Qr], PixelsPerMillimeter));
  }

  [Fact]
  public void Apply_BadArguments_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => BarcodeResultFilter.Apply(null!, BarcodeTypes.Default, 1)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => BarcodeResultFilter.Apply([], null!, 1)); // null! tests the guard.
    Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeResultFilter.Apply([], BarcodeTypes.Default, 0));
  }

  private static IReadOnlyList<BarcodeResult> Apply(params BarcodeResult[] results) =>
    BarcodeResultFilter.Apply(results, BarcodeTypes.Default, PixelsPerMillimeter);

  private static BarcodeResult Result(string value, BarcodeType type = BarcodeType.Code128, int lines = 20, double left = 0, double top = 0, double width = 100) =>
    new(type, value, true, lines, new BarcodeCorners(new(left, top), new(left + width, top), new(left + width, top + 60), new(left, top + 60)));
}