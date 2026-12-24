using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class RenderLimitsTests
{
  [Theory]
  [InlineData(1)]
  [InlineData(RenderLimits.MaxPages)]
  public void CheckPageCount_WithinTheLimit_Passes(int pageCount)
  {
    RenderLimits.CheckPageCount(pageCount);
  }

  [Fact]
  public void CheckPageCount_Zero_IsRejectedAsHavingNoPages()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => RenderLimits.CheckPageCount(0));

    Assert.Equal(RenderLimits.NoPagesMessage, ex.Message);
  }

  [Fact]
  public void CheckPageCount_OverTheLimit_IsRejectedWithBothNumbers()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => RenderLimits.CheckPageCount(RenderLimits.MaxPages + 1));

    Assert.Equal("The file has 2,001 pages; at most 2,000 are allowed.", ex.Message);
  }

  [Theory]
  [InlineData(1, 1)]
  [InlineData(RenderLimits.MaxSide, 5000)]
  [InlineData(12_247, 12_247)]
  public void CheckFrame_WithinTheLimits_Passes(int width, int height)
  {
    RenderLimits.CheckFrame(width, height);
  }

  [Theory]
  [InlineData(0, 10)]
  [InlineData(10, 0)]
  [InlineData(-1, 10)]
  public void CheckFrame_NoPixels_IsRejectedAsDamaged(int width, int height)
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => RenderLimits.CheckFrame(width, height));

    Assert.Equal(RenderLimits.DamagedImageMessage, ex.Message);
  }

  [Fact]
  public void CheckFrame_SideTooLong_IsRejectedNamingTheSideLimit()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => RenderLimits.CheckFrame(10, RenderLimits.MaxSide + 1));

    Assert.Contains("no side may be longer than 30,000 pixels", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void CheckFrame_TooManyPixels_IsRejectedNamingThePixelLimit()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => RenderLimits.CheckFrame(15_000, 10_001));

    Assert.Contains("at most 150 million pixels", ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(595, 842, 320, 226, 320)]
  [InlineData(842, 595, 320, 320, 226)]
  [InlineData(100, 100, 320, 320, 320)]
  [InlineData(10_000, 1, 320, 320, 1)]
  public void Fit_Size_KeepsTheAspectRatioInsideTheSquare(double width, double height, int side, int expectedWidth, int expectedHeight)
  {
    Assert.Equal((expectedWidth, expectedHeight), RenderLimits.Fit(width, height, side));
  }

  [Theory]
  [InlineData(0, 10, 10)]
  [InlineData(10, 0, 10)]
  [InlineData(10, 10, 0)]
  public void Fit_NonPositiveArgument_ThrowsArgumentOutOfRange(double width, double height, int side)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => RenderLimits.Fit(width, height, side));
  }

  [Theory]
  [InlineData(612, 792, 2550, 3300)]
  [InlineData(0.1, 72, 1, 300)]
  public void OcrSize_OrdinaryPage_IsAt300Dpi(double width, double height, int expectedWidth, int expectedHeight)
  {
    Assert.Equal((expectedWidth, expectedHeight), RenderLimits.OcrSize(width, height));
  }

  [Fact]
  public void OcrSize_HugePage_StaysWithinThePixelLimitAndKeepsTheShape()
  {
    // A 12-megapixel photo without a resolution is a page of 3000 × 2250 pt: 117 million pixels at 300 DPI.
    (int width, int height) = RenderLimits.OcrSize(3000, 2250);

    Assert.InRange((long)width * height, RenderLimits.MaxOcrPixels - 20_000, RenderLimits.MaxOcrPixels);
    Assert.Equal(3000.0 / 2250, (double)width / height, 0.001);
  }

  [Theory]
  [InlineData(0, 10)]
  [InlineData(10, -1)]
  public void OcrSize_NonPositiveSide_ThrowsArgumentOutOfRange(double width, double height)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => RenderLimits.OcrSize(width, height));
  }

  [Theory]
  [InlineData(300, 300.0, 72.0)]
  [InlineData(96, null, 72.0)]
  [InlineData(96, 0.0, 72.0)]
  [InlineData(200, 100.0, 144.0)]
  public void ToPoints_PixelsAndResolution_GivesPoints(int pixels, double? dpi, double expected)
  {
    Assert.Equal(expected, RenderLimits.ToPoints(pixels, dpi), 6);
  }

  [Theory]
  [InlineData(SKEncodedOrigin.TopLeft, new double[] { 100, 0, 0, 50, 0, 0 })]
  [InlineData(SKEncodedOrigin.TopRight, new double[] { -100, 0, 0, 50, 100, 0 })]
  [InlineData(SKEncodedOrigin.BottomRight, new double[] { -100, 0, 0, -50, 100, 50 })]
  [InlineData(SKEncodedOrigin.BottomLeft, new double[] { 100, 0, 0, -50, 0, 50 })]
  [InlineData(SKEncodedOrigin.LeftTop, new double[] { 0, -50, -100, 0, 100, 50 })]
  [InlineData(SKEncodedOrigin.RightTop, new double[] { 0, -50, 100, 0, 0, 50 })]
  [InlineData(SKEncodedOrigin.RightBottom, new double[] { 0, 50, 100, 0, 0, 0 })]
  [InlineData(SKEncodedOrigin.LeftBottom, new double[] { 0, 50, -100, 0, 100, 0 })]
  public void Placement_Orientation_MapsTheImageOntoThePage(SKEncodedOrigin origin, double[] expected)
  {
    Assert.Equal(expected, PdfImagePage.Placement(100, 50, origin));
  }
}