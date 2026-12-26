using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Filters;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class ImagePageRendererTests
{
  [Fact]
  public void CreatePagePdf_Jpeg_PutsTheOriginalBytesInThePageUnchanged()
  {
    byte[] jpeg = TestFiles.Jpeg(120, 80, SKColors.Orange);

    using (ImagePageRenderer renderer = ImagePageRenderer.Open(jpeg))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      PdfDictionary image = TestFiles.FirstImage(page);
      Assert.Equal("/DCTDecode", image.Elements.GetName("/Filter"));
      Assert.Equal("/DeviceRGB", image.Elements.GetName("/ColorSpace"));
      Assert.Equal(jpeg, image.Stream.Value);
    }
  }

  [Fact]
  public void CreatePagePdf_Png_StoresThePixelsLosslessly()
  {
    using (SKBitmap bitmap = TestFiles.TwoColorBitmap(10, 4))
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Encode(bitmap, SKEncodedImageFormat.Png)))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      PdfDictionary image = TestFiles.FirstImage(page);
      Assert.Equal("/FlateDecode", image.Elements.GetName("/Filter"));
      Assert.Equal((10, 4, 8), (image.Elements.GetInteger("/Width"), image.Elements.GetInteger("/Height"), image.Elements.GetInteger("/BitsPerComponent")));
      byte[] samples = new FlateDecode().Decode(image.Stream.Value);
      byte[] expected = new byte[10 * 4 * 3];
      for (int pixel = 0; pixel < 40; pixel++)
      {
        SKColor color = bitmap.GetPixel(pixel % 10, pixel / 10);
        (expected[pixel * 3], expected[(pixel * 3) + 1], expected[(pixel * 3) + 2]) = (color.Red, color.Green, color.Blue);
      }

      Assert.Equal(expected, samples);
      Assert.Null(image.Elements.GetReference("/SMask"));
    }
  }

  [Fact]
  public void CreatePagePdf_PngWithTransparency_AddsASoftMask()
  {
    byte[] png = TestFiles.Png(8, 8, new SKColor(0, 0, 255, 128));

    using (ImagePageRenderer renderer = ImagePageRenderer.Open(png))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      PdfReference? mask = TestFiles.FirstImage(page).Elements.GetReference("/SMask");
      Assert.NotNull(mask);
      PdfDictionary maskImage = Assert.IsType<PdfDictionary>(mask.Value, exactMatch: false);
      Assert.All(new FlateDecode().Decode(maskImage.Stream.Value), a => Assert.Equal(128, a));
    }
  }

  [Theory]
  [InlineData(SKEncodedImageFormat.Png)]
  [InlineData(SKEncodedImageFormat.Jpeg)]
  public void CreatePagePdf_Image_IsDrawnOnThePageWhenThePdfIsRendered(SKEncodedImageFormat format)
  {
    // The page PDF is what OCR reads (ING-3): a reader that draws only the page content must see the image.
    using (SKBitmap bitmap = TestFiles.Bitmap(60, 40, SKColors.Orange))
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Encode(bitmap, format)))
    using (PdfPageRenderer pdf = PdfPageRenderer.Open(renderer.CreatePagePdf(0)))
    {
      (int _, byte[] jpeg) = Assert.Single(pdf.RenderImages([0], 60, 90));
      using (SKBitmap rendered = TestFiles.Decode(jpeg))
      {
        Assert.True(TestFiles.IsNear(rendered.GetPixel(rendered.Width / 2, rendered.Height / 2), SKColors.Orange), "The rendered page shows the image, not a blank page.");
      }
    }
  }

  [Fact]
  public void CreatePagePdf_PngWithResolution_SizesThePageFromIt()
  {
    // 96 px at the default 96 dpi is one inch, 72 points.
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Png(96, 48, SKColors.Gray)))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      Assert.Equal((72, 36), ((int)Math.Round(page.Pages[0].Width.Point), (int)Math.Round(page.Pages[0].Height.Point)));
    }
  }

  [Fact]
  public void RenderImages_LargeJpeg_FitsTheThumbnailSize()
  {
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Jpeg(1600, 1000, SKColors.Teal)))
    {
      (int index, byte[] jpeg) = Assert.Single(renderer.RenderImages([0], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality));

      Assert.Equal(0, index);
      using (SKBitmap bitmap = TestFiles.Decode(jpeg))
      {
        Assert.Equal((320, 200), (bitmap.Width, bitmap.Height));
        Assert.True(TestFiles.IsNear(bitmap.GetPixel(160, 100), SKColors.Teal));
      }
    }
  }

  [Fact]
  public void RenderImages_SmallImage_IsScaledUpToTheSize()
  {
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Png(40, 80, SKColors.Purple)))
    {
      (int _, byte[] jpeg) = Assert.Single(renderer.RenderImages([0], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality));

      using (SKBitmap bitmap = TestFiles.Decode(jpeg))
      {
        Assert.Equal((160, 320), (bitmap.Width, bitmap.Height));
      }
    }
  }

  [Fact]
  public void RenderImages_TransparentPng_IsDrawnOnWhite()
  {
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Png(20, 20, SKColors.Transparent)))
    {
      (int _, byte[] jpeg) = Assert.Single(renderer.RenderImages([0], 20, 90));

      using (SKBitmap bitmap = TestFiles.Decode(jpeg))
      {
        Assert.True(TestFiles.IsNear(bitmap.GetPixel(10, 10), SKColors.White));
      }
    }
  }

  [Fact]
  public void Open_CutOffJpeg_IsRejectedWhenThePageIsMade()
  {
    byte[] jpeg = TestFiles.Jpeg(400, 300, SKColors.Red);

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() =>
    {
      using (ImagePageRenderer renderer = ImagePageRenderer.Open(jpeg[..(jpeg.Length / 2)]))
      {
        renderer.CreatePagePdf(0);
      }
    });

    Assert.Equal(RenderLimits.TruncatedMessage, ex.Message);
  }

  [Fact]
  public void Open_PngLongerThanTheLimit_IsRejected()
  {
    byte[] png = TestFiles.Png(RenderLimits.MaxSide + 1, 1, SKColors.Black);

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => ImagePageRenderer.Open(png));

    Assert.Contains("30,000 pixels", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Open_Garbage_IsRejectedAsDamaged()
  {
    byte[] bytes = [0xFF, 0xD8, 0xFF, 0x00, 0x01, 0x02, 0x03];

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => ImagePageRenderer.Open(bytes));

    Assert.Contains(ex.Message, new[] { RenderLimits.DamagedImageMessage, RenderLimits.TruncatedMessage });
  }

  [Fact]
  public void CreatePagePdf_IndexOtherThanZero_ThrowsArgumentOutOfRange()
  {
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.Png(4, 4, SKColors.Black)))
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CreatePagePdf(1));
    }
  }

  [Fact]
  public void RenderForOcr_TurnedPhoto_IsUpright()
  {
    using (ImagePageRenderer renderer = ImagePageRenderer.Open(TestFiles.TurnedJpeg(TestFiles.Jpeg(400, 200, SKColors.Gray))))
    {
      PageSize size = renderer.SizeOf(0);
      GrayImage image = renderer.RenderForOcr(0);

      Assert.Equal(size.WidthPoints * 2, size.HeightPoints, 3);
      Assert.Equal(image.Width * 2, image.Height);
    }
  }
}