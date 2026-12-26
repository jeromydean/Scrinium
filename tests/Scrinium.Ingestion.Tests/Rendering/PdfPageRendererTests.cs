using PdfSharp.Pdf;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class PdfPageRendererTests
{
  private static readonly int[] FirstAndThird = [0, 2];

  [Fact]
  public void Open_SyntheticDocument_CountsItsPages()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      Assert.Equal(3, renderer.PageCount);
    }
  }

  [Fact]
  public void RenderImages_Thumbnails_AreJpegsThatFitTheLongerSideAndKeepTheAspectRatio()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(2)))
    {
      List<(int SourceIndex, byte[] Jpeg)> images = renderer.RenderImages([0, 1], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality).ToList();

      Assert.Equal([0, 1], images.Select(i => i.SourceIndex));
      foreach ((int _, byte[] jpeg) in images)
      {
        Assert.Equal([0xFF, 0xD8, 0xFF], jpeg[..3]);
        using (SKBitmap bitmap = TestFiles.Decode(jpeg))
        {
          // A4 is 595 × 842 points.
          Assert.Equal(RenderLimits.Fit(SyntheticPdf.PageWidth, SyntheticPdf.PageHeight, RenderLimits.ThumbnailSide), (bitmap.Width, bitmap.Height));
        }
      }
    }
  }

  [Fact]
  public void RenderImages_EachPage_ShowsThatPagesBackgroundColor()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      foreach ((int index, byte[] jpeg) in renderer.RenderImages([0, 1, 2], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality))
      {
        (byte red, byte green, byte blue) = SyntheticPdf.PageColors[index];
        using (SKBitmap bitmap = TestFiles.Decode(jpeg))
        {
          SKColor center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
          Assert.True(TestFiles.IsNear(center, new SKColor(red, green, blue)), $"Page {index}: {center}");
        }
      }
    }
  }

  [Fact]
  public void RenderImages_SomePages_RendersOnlyThose()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      Assert.Equal(FirstAndThird, renderer.RenderImages(FirstAndThird, 64, 80).Select(i => i.SourceIndex));
    }
  }

  [Fact]
  public void RenderImages_RotatedPage_IsLandscape()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.RotatedPdf(90)))
    {
      (int _, byte[] jpeg) = Assert.Single(renderer.RenderImages([0], RenderLimits.ThumbnailSide, RenderLimits.ThumbnailQuality));

      using (SKBitmap bitmap = TestFiles.Decode(jpeg))
      {
        Assert.Equal((RenderLimits.ThumbnailSide, RenderLimits.Fit(SyntheticPdf.PageHeight, SyntheticPdf.PageWidth, RenderLimits.ThumbnailSide).Height), (bitmap.Width, bitmap.Height));
      }
    }
  }

  [Fact]
  public void CreatePagePdf_EachPage_IsAOnePagePdfOfTheSameSize()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      for (int index = 0; index < 3; index++)
      {
        using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(index)))
        {
          Assert.Equal(1, page.PageCount);
          Assert.Equal((SyntheticPdf.PageWidth, SyntheticPdf.PageHeight), ((int)page.Pages[0].Width.Point, (int)page.Pages[0].Height.Point));
        }
      }
    }
  }

  [Fact]
  public void CreatePagePdf_SecondPage_RendersAsThatPage()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    using (PdfPageRenderer page = PdfPageRenderer.Open(renderer.CreatePagePdf(1)))
    {
      (int _, byte[] jpeg) = Assert.Single(page.RenderImages([0], 64, 90));

      using (SKBitmap bitmap = TestFiles.Decode(jpeg))
      {
        (byte red, byte green, byte blue) = SyntheticPdf.PageColors[1];
        Assert.True(TestFiles.IsNear(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2), new SKColor(red, green, blue)));
      }
    }
  }

  [Fact]
  public void CreatePagePdf_RotatedPage_KeepsTheRotation()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.RotatedPdf(90)))
    using (PdfDocument page = TestFiles.OpenPdf(renderer.CreatePagePdf(0)))
    {
      Assert.Equal(90, page.Pages[0].Rotate);
    }
  }

  [Fact]
  public void Open_PasswordProtected_IsRejectedAsPasswordProtected()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => PdfPageRenderer.Open(TestFiles.PasswordProtectedPdf("synthetic-secret")));

    Assert.Equal(RenderLimits.PasswordProtectedMessage, ex.Message);
  }

  [Fact]
  public void Open_CutOffFile_IsRejectedAsIncomplete()
  {
    byte[] pdf = TestFiles.Pdf(2);

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => PdfPageRenderer.Open(pdf[..(pdf.Length / 3)]));

    Assert.Equal(RenderLimits.TruncatedMessage, ex.Message);
  }

  [Fact]
  public void Open_GarbageAfterTheHeader_IsRejectedAsDamaged()
  {
    byte[] pdf = "%PDF-1.4\nnot really a pdf at all\n%%EOF\n"u8.ToArray();

    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => PdfPageRenderer.Open(pdf));

    Assert.Equal(RenderLimits.DamagedPdfMessage, ex.Message);
  }

  [Fact]
  public void Open_MorePagesThanAllowed_IsRejectedWithTheCount()
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => PdfPageRenderer.Open(TestFiles.Pdf(RenderLimits.MaxPages + 1)));

    Assert.Contains("2,001 pages", ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("%PDF-1.4 body\n%%EOF\n", false)]
  [InlineData("%PDF-1.4 body\n%%EOF", false)]
  [InlineData("%PDF-1.4 body without an end", true)]
  [InlineData("", true)]
  public void LooksTruncated_Ending_TellsWhetherTheEndMarkerIsMissing(string pdf, bool expected)
  {
    Assert.Equal(expected, PdfPageRenderer.LooksTruncated(System.Text.Encoding.ASCII.GetBytes(pdf)));
  }

  [Fact]
  public void CreatePagePdf_IndexPastTheEnd_ThrowsArgumentOutOfRange()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(1)))
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => renderer.CreatePagePdf(1));
    }
  }

  [Fact]
  public void RenderForOcr_RotatedPage_IsLandscapeAsShown()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.RotatedPdf(90)))
    {
      PageSize size = renderer.SizeOf(0);
      GrayImage image = renderer.RenderForOcr(0);

      Assert.Equal((SyntheticPdf.PageHeight, SyntheticPdf.PageWidth), ((int)Math.Round(size.WidthPoints), (int)Math.Round(size.HeightPoints)));
      Assert.True(image.Width > image.Height);
    }
  }
}