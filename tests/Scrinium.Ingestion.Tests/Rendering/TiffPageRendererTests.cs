using PdfSharp.Pdf;
using PdfSharp.Pdf.Filters;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class TiffPageRendererTests
{
  [Fact]
  public void Open_MultiFrameTiff_HasOnePagePerFrame()
  {
    byte[] tiff = TestFiles.Tiff(
      new TestFiles.TiffFrame(64, 32, Bilevel: true),
      new TestFiles.TiffFrame(40, 40, Bilevel: false),
      new TestFiles.TiffFrame(16, 48, Bilevel: true));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    {
      Assert.Equal(3, renderer.PageCount);
    }
  }

  [Fact]
  public void CreatePagePdf_Frame_IsDrawnOnThePageWhenThePdfIsRendered()
  {
    // The page PDF is what OCR reads (ING-3): a reader that draws only the page content must see the frame.
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(60, 40, Bilevel: false, Color: SKColors.Orange));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    using (PdfPageRenderer pdf = PdfPageRenderer.Open(renderer.CreatePagePdf(0)))
    {
      (int _, byte[] jpeg) = Assert.Single(pdf.RenderImages([0], 60, 90));
      using (SKBitmap rendered = TestFiles.Decode(jpeg))
      {
        Assert.True(TestFiles.IsNear(rendered.GetPixel(rendered.Width / 2, rendered.Height / 2), SKColors.Orange), "The rendered page shows the frame, not a blank page.");
      }
    }
  }

  [Fact]
  public void CreatePagePdf_BlackAndWhiteFrame_StaysOneBitGray()
  {
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(64, 8, Bilevel: true));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      PdfDictionary image = TestFiles.FirstImage(page);
      Assert.Equal(("/DeviceGray", 1), (image.Elements.GetName("/ColorSpace"), image.Elements.GetInteger("/BitsPerComponent")));
      // MinIsWhite: a 1 bit is black, which /Decode [1 0] says. Each row: left half white, right half black.
      byte[] samples = new FlateDecode().Decode(image.Stream.Value);
      Assert.Equal(8 * 8, samples.Length);
      Assert.Equal([0x00, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF], samples[..8]);
    }
  }

  [Fact]
  public void CreatePagePdf_ColorFrame_IsEightBitRgb()
  {
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(5, 5, Bilevel: false, Color: new SKColor(10, 200, 30)));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      PdfDictionary image = TestFiles.FirstImage(page);
      Assert.Equal(("/DeviceRGB", 8), (image.Elements.GetName("/ColorSpace"), image.Elements.GetInteger("/BitsPerComponent")));
      byte[] samples = new FlateDecode().Decode(image.Stream.Value);
      Assert.Equal([10, 200, 30], samples[..3]);
    }
  }

  [Fact]
  public void CreatePagePdf_Frame_SizesThePageFromItsResolution()
  {
    // 400 × 200 px at 200 dpi is 2 × 1 inches.
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(400, 200, Bilevel: true, Dpi: 200));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      Assert.Equal((144, 72), ((int)Math.Round(page.Pages[0].Width.Point), (int)Math.Round(page.Pages[0].Height.Point)));
    }
  }

  [Fact]
  public void RenderImages_Frames_AreThumbnailsOfEachFrame()
  {
    byte[] tiff = TestFiles.Tiff(
      new TestFiles.TiffFrame(640, 320, Bilevel: true),
      new TestFiles.TiffFrame(100, 200, Bilevel: false, Color: SKColors.Red));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    {
      List<(int SourceIndex, byte[] Jpeg)> images = renderer.RenderImages([0, 1], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality).ToList();

      using (SKBitmap first = TestFiles.Decode(images[0].Jpeg))
      using (SKBitmap second = TestFiles.Decode(images[1].Jpeg))
      {
        Assert.Equal((320, 160), (first.Width, first.Height));
        Assert.True(TestFiles.IsNear(first.GetPixel(40, 80), SKColors.White));
        Assert.True(TestFiles.IsNear(first.GetPixel(280, 80), SKColors.Black));
        Assert.Equal((160, 320), (second.Width, second.Height));
        Assert.True(TestFiles.IsNear(second.GetPixel(80, 160), SKColors.Red));
      }
    }
  }

  [Fact]
  public void Open_CutOffTiff_IsRejected()
  {
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(64, 64, Bilevel: false), new TestFiles.TiffFrame(64, 64, Bilevel: false));

    Assert.Throws<IngestionRejectedException>(() =>
    {
      using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff[..40]))
      {
        renderer.CreatePagePdf(0);
      }
    });
  }

  [Fact]
  public void Open_FrameLongerThanTheLimit_IsRejected()
  {
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(RenderLimits.MaxSide + 8, 1, Bilevel: true));

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => TiffPageRenderer.Open(tiff));

    Assert.Contains("30,000 pixels", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void RenderForOcr_FaxWithTwoResolutions_HasThePagesShape()
  {
    // A fax: 200 × 100 dpi, so 400 × 200 px are a page of 2 × 2 inches.
    byte[] tiff = TestFiles.Tiff(new TestFiles.TiffFrame(400, 200, Bilevel: true, Dpi: 200, DpiY: 100));

    using (TiffPageRenderer renderer = TiffPageRenderer.Open(tiff))
    {
      PageSize size = renderer.SizeOf(0);
      GrayImage image = renderer.RenderForOcr(0);

      Assert.Equal((144.0, 144.0), (Math.Round(size.WidthPoints, 1), Math.Round(size.HeightPoints, 1)));
      Assert.Equal(image.Width, image.Height);
      Assert.Equal(image.Width / 50.8, size.PixelsPerMillimeter(image), 2);
    }
  }

  [Fact]
  public void SizeOf_PageThatDoesNotExist_ThrowsArgumentOutOfRange()
  {
    using (TiffPageRenderer renderer = TiffPageRenderer.Open(TestFiles.Tiff(new TestFiles.TiffFrame(64, 64, Bilevel: true))))
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SizeOf(1));
      Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SizeOf(-1));
    }
  }
}