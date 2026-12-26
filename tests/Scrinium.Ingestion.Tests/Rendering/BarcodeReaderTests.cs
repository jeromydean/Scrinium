using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class BarcodeReaderTests
{
  private const double PixelsPerMillimeter = RenderLimits.OcrDpi / 25.4;
  private const double PointsPerMillimeter = 72 / 25.4;

  public static TheoryData<BarcodeType, string> DefaultTypes => new()
  {
    { BarcodeType.Code128, "INV-2736-0001" },
    { BarcodeType.Code39, "PART-4711" },
    { BarcodeType.Code93, "LOT-0815" },
    { BarcodeType.Codabar, "A123456B" },
    { BarcodeType.Ean13, "2000000000015" },
    { BarcodeType.Ean8, "20000004" },
    { BarcodeType.UpcA, "042100005264" },
    { BarcodeType.UpcE, "04252614" },
    { BarcodeType.DataBar, "09501101530003" },
    { BarcodeType.Itf14, "10012345678902" },
    { BarcodeType.Qr, "https://example.com/documents/42" },
    { BarcodeType.MicroQr, "MICRO-7" },
    { BarcodeType.RectangularMicroQr, "RMQR-1" },
    { BarcodeType.DataMatrix, "DM|0815|A" },
    { BarcodeType.Pdf417, "PDF417 synthetic value" },
    { BarcodeType.MicroPdf417, "MICROPDF-3" },
    { BarcodeType.Aztec, "AZTEC-99" },
  };

  [Theory]
  [MemberData(nameof(DefaultTypes))]
  public void Run_PageWithEachDefaultType_ReturnsItsTypeAndPrintedValue(BarcodeType type, string value)
  {
    RenderedBarcode found = Assert.Single(Read(BarcodePages.Pdf(1, BarcodePages.Place(type, value))));

    Assert.Equal((0, type.ToString()), (found.SourceIndex, found.Type));
    // DataBar holds a GTIN, whose application identifier (01) belongs to the value.
    Assert.Equal(type == BarcodeType.DataBar ? "01" + value : value, found.Value);
  }

  [Fact]
  public void DefaultTypes_CoverEveryTypeReadByDefault()
  {
    Assert.Equal(BarcodeTypes.Default, DefaultTypes.Select(row => row.Data.Item1));
  }

  [Theory]
  [InlineData(10)]
  [InlineData(-10)]
  [InlineData(90)]
  public void ReadPage_TurnedPage_FindsTheCode(double degrees)
  {
    GrayImage page = BarcodePages.Render(BarcodePages.Pdf(1, BarcodePages.Place(BarcodeType.Code128, "INV-2736-0001")));

    IReadOnlyList<BarcodeResult> found = BarcodeReader.ReadPage(PageStraightener.Rotate(page, degrees), PixelsPerMillimeter, BarcodeTypes.Default);

    Assert.Equal("INV-2736-0001", Assert.Single(found).Value);
  }

  [Fact]
  public void ReadPage_UpsideDownPage_FindsTheCodeWithItsStartAtTheRight()
  {
    GrayImage page = BarcodePages.Render(BarcodePages.Pdf(1, BarcodePages.Place(BarcodeType.Code128, "INV-2736-0001")));
    GrayImage upsideDown = page with { Pixels = page.Pixels.Reverse().ToArray() };

    BarcodeResult found = Assert.Single(BarcodeReader.ReadPage(upsideDown, PixelsPerMillimeter, BarcodeTypes.Default));

    Assert.Equal("INV-2736-0001", found.Value);
    Assert.True(found.Corners.TopLeft.X > found.Corners.TopRight.X);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(90)]
  [InlineData(10)]
  [InlineData(-10)]
  public void ReadPage_QrCode_GivesItsCornersWithinAMillimeter(double degrees)
  {
    SyntheticPdfBarcode drawn = BarcodePages.Place(BarcodeType.Qr, "https://example.com/documents/42");
    GrayImage upright = BarcodePages.Render(BarcodePages.Pdf(1, drawn));
    GrayImage page = PageStraightener.Rotate(upright, degrees);

    BarcodeCorners corners = Assert.Single(BarcodeReader.ReadPage(page, PixelsPerMillimeter, BarcodeTypes.Default)).Corners;

    double left = drawn.Left / PointsPerMillimeter;
    double right = (drawn.Left + drawn.Width) / PointsPerMillimeter;
    double top = (SyntheticPdf.PageHeight - drawn.Bottom - drawn.Height) / PointsPerMillimeter;
    double bottom = (SyntheticPdf.PageHeight - drawn.Bottom) / PointsPerMillimeter;
    AssertNear(Turned(left, top), corners.TopLeft);
    AssertNear(Turned(right, top), corners.TopRight);
    AssertNear(Turned(right, bottom), corners.BottomRight);
    AssertNear(Turned(left, bottom), corners.BottomLeft);

    // Where a point of the upright page is on the turned one, in millimeters.
    (double X, double Y) Turned(double x, double y)
    {
      (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
      double dx = x - (upright.Width / PixelsPerMillimeter / 2);
      double dy = y - (upright.Height / PixelsPerMillimeter / 2);
      return ((dx * cos) - (dy * sin) + (page.Width / PixelsPerMillimeter / 2), (dx * sin) + (dy * cos) + (page.Height / PixelsPerMillimeter / 2));
    }

    void AssertNear((double X, double Y) expected, BarcodePoint actual)
    {
      Assert.Equal(expected.X, actual.X * page.Width / PixelsPerMillimeter, 1.0);
      Assert.Equal(expected.Y, actual.Y * page.Height / PixelsPerMillimeter, 1.0);
    }
  }

  [Fact]
  public void Run_PageWithTwoCodes_ReturnsBothFromTopToBottom()
  {
    byte[] pdf = BarcodePages.Pdf(1, BarcodePages.Place(BarcodeType.Qr, "LOWER", bottom: 80), BarcodePages.Place(BarcodeType.Code128, "UPPER", bottom: 300));

    Assert.Equal(["UPPER", "LOWER"], Read(pdf).Select(b => b.Value));
  }

  [Fact]
  public void Run_PageWithoutBarcodes_ReturnsNone()
  {
    RenderManifest manifest = BarcodeReader.Run(BarcodePages.Pdf(1), [0], BarcodeTypes.Default);

    Assert.Equal((RenderManifest.Rendered, 1), (manifest.Status, manifest.PageCount));
    Assert.NotNull(manifest.Barcodes);
    Assert.Empty(manifest.Barcodes);
  }

  [Fact]
  public void Run_SomePagesAskedFor_ReadsOnlyThoseThatExist()
  {
    byte[] pdf = BarcodePages.Pdf(3, BarcodePages.Place(BarcodeType.Qr, "ONE", 0), BarcodePages.Place(BarcodeType.Qr, "TWO", 1), BarcodePages.Place(BarcodeType.Qr, "THREE", 2));

    RenderManifest manifest = BarcodeReader.Run(pdf, [1, 2, 7], BarcodeTypes.Default);

    Assert.NotNull(manifest.Barcodes);
    Assert.Equal([(1, "TWO"), (2, "THREE")], manifest.Barcodes.Select(b => (b.SourceIndex, b.Value)));
  }

  [Fact]
  public void Run_ItfOfAnotherLength_IsReadOnlyWhenTurnedOn()
  {
    byte[] pdf = BarcodePages.Pdf(1, BarcodePages.Place(BarcodeType.Itf, "0012345678"));

    Assert.Empty(Read(pdf));
    Assert.Equal("0012345678", Assert.Single(Read(pdf, [BarcodeType.Itf])).Value);
  }

  [Theory]
  [InlineData(SKEncodedImageFormat.Png)]
  [InlineData(SKEncodedImageFormat.Jpeg)]
  public void Run_Image_ReadsItsBarcode(SKEncodedImageFormat format)
  {
    using (SKBitmap bitmap = ToBitmap(BarcodePages.Render(BarcodePages.Pdf(1, BarcodePages.Place(BarcodeType.Code128, "SCAN-1")))))
    {
      Assert.Equal("SCAN-1", Assert.Single(Read(TestFiles.Encode(bitmap, format))).Value);
    }
  }

  [Fact]
  public void Run_NotADocument_ThrowsIngestionRejected()
  {
    Assert.Throws<IngestionRejectedException>(() => Read("just text"u8.ToArray()));
  }

  private static IReadOnlyList<RenderedBarcode> Read(byte[] source, IReadOnlyCollection<BarcodeType>? types = null) =>
    BarcodeReader.Run(source, [0], types ?? BarcodeTypes.Default).Barcodes ?? throw new InvalidOperationException("No barcode list.");

  private static SKBitmap ToBitmap(GrayImage image)
  {
    SKBitmap bitmap = new(new SKImageInfo(image.Width, image.Height, SKColorType.Gray8, SKAlphaType.Opaque));
    for (int y = 0; y < image.Height; y++)
    {
      image.Pixels.AsSpan(y * image.Width, image.Width).CopyTo(bitmap.GetPixelSpan()[(y * bitmap.RowBytes)..]);
    }

    return bitmap;
  }
}