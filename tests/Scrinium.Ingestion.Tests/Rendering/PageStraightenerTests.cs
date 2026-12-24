using PdfSharp.Pdf;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class PageStraightenerTests : IDisposable
{
  private readonly DirectoryInfo _output = Directory.CreateTempSubdirectory("scrinium-straighten-");

  [Fact]
  public void Straighten_TiltedPage_TurnsTheLinesLevel()
  {
    (GrayImage image, double degrees)? straight = PageStraightener.Straighten(TextImages.Page(20.6, around: 32));

    Assert.NotNull(straight);
    Assert.Equal(20.6, straight.Value.degrees, 0.3);
    (double left, _) = SkewEstimator.Measure(straight.Value.image);
    Assert.Equal(0, left, 0.3);
  }

  [Fact]
  public void Straighten_NoTextLines_IsNull()
  {
    Assert.Null(PageStraightener.Straighten(TextImages.Flat(800, 1000, 250)));
  }

  [Theory]
  [InlineData(30)]
  [InlineData(-30)]
  public void Rotate_MarkInACorner_StaysOnTheLargerCanvasWhereTheMathSays(double degrees)
  {
    // The mapping back onto the page (StraightenedPage, OcrTextLayer) turns around the shared center by the same angle.
    GrayImage page = TextImages.WithBox(TextImages.Flat(400, 600, 255), 10, 20, 20, 30, 0);

    GrayImage turned = PageStraightener.Rotate(page, degrees);

    (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
    double x = 15 - 200;
    double y = 25 - 300;
    int expectedX = (int)Math.Round((x * cos) - (y * sin) + (turned.Width / 2.0));
    int expectedY = (int)Math.Round((x * sin) + (y * cos) + (turned.Height / 2.0));
    Assert.InRange(expectedX, 0, turned.Width - 1);
    Assert.InRange(expectedY, 0, turned.Height - 1);
    Assert.True(TextImages.At(turned, expectedX, expectedY) < 64);
    Assert.InRange(turned.Pixels.Count(p => p < 128), 80, 120);
  }

  [Fact]
  public void Rotate_ByZero_KeepsTheSize()
  {
    GrayImage turned = PageStraightener.Rotate(TextImages.Flat(40, 60, 255), 0);

    Assert.Equal((40, 60), (turned.Width, turned.Height));
  }

  [Fact]
  public void ToPdf_Image_IsAOneBitPageOfOnePixelPerThreeHundredthInch()
  {
    byte[] pdf = PageStraightener.ToPdf(TextImages.Flat(601, 900, 255));

    using (PdfDocument document = TestFiles.OpenPdf(pdf))
    {
      Assert.Equal(1, document.PageCount);
      Assert.Equal(601 * 0.24, document.Pages[0].Width.Point, 0.01);
      Assert.Equal(900 * 0.24, document.Pages[0].Height.Point, 0.01);
      Assert.Equal(1, TestFiles.FirstImage(document).Elements.GetInteger("/BitsPerComponent"));
    }

    using (PdfPageRenderer page = PdfPageRenderer.Open(pdf))
    {
      Assert.All(page.RenderForOcr(0).Pixels, p => Assert.Equal(255, p));
    }
  }

  [Fact]
  public void Run_TiltedPagePdf_WritesTheCopyAndItsMeasures()
  {
    RenderManifest manifest = PageStraightener.Run(TextImages.Pdf(TextImages.Page(12)), _output.FullName);

    StraightenedPageFile? file = RenderManifest.FromJson(manifest.ToJson()).Straightened;
    Assert.NotNull(file);
    Assert.Equal(12, file.SkewDegrees, 0.3);
    Assert.InRange(file.PageWidth, 1199, 1200);
    Assert.InRange(file.PageHeight, 1599, 1600);
    Assert.True(file.ImageWidth > file.PageWidth && file.ImageHeight > file.PageHeight);
    Assert.Equal("%PDF"u8.ToArray(), File.ReadAllBytes(Path.Combine(_output.FullName, file.File))[..4]);
  }

  [Fact]
  public void Run_BlankPagePdf_WritesNoCopy()
  {
    RenderManifest manifest = PageStraightener.Run(TextImages.Pdf(TextImages.Flat(800, 1000, 255)), _output.FullName);

    Assert.Equal((RenderManifest.Rendered, null), (manifest.Status, manifest.Straightened));
    Assert.Empty(_output.GetFiles());
  }

  [Fact]
  public void Run_NotAPdf_IsRejected()
  {
    Assert.Throws<IngestionRejectedException>(() => PageStraightener.Run([1, 2, 3], _output.FullName));
  }

  public void Dispose() => _output.Delete(recursive: true);
}