using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class PdfPageRendererTests
{
  private const string Font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>";

  // A blue box near the lower left and a word, so a turned, shifted or resized page looks different.
  private const string Drawing = "0 0 1 rg 60 80 120 60 re f 0 g BT /F1 24 Tf 80 300 Td (Synthetic) Tj ET";

  private static readonly int[] FirstAndThird = [0, 2];
  private static readonly int[] OutOfOrder = [2, 0, 1, 2];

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
  public void CreatePagePdf_EachPage_KeepsOnlyThatPagesText()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      for (int index = 0; index < 3; index++)
      {
        IReadOnlyList<string> texts = Texts(renderer.CreatePagePdf(index));

        Assert.Contains($"Synthetic page {index + 1}", texts);
        Assert.Contains($"Page {index + 1} of 3", texts);
        Assert.DoesNotContain($"Synthetic page {((index + 1) % 3) + 1}", texts);
      }
    }
  }

  [Theory]
  [InlineData("/MediaBox [0 0 400 600] /Rotate 90", "")]
  [InlineData("/MediaBox [0 0 400 600] /Rotate 270", "")]
  [InlineData("/MediaBox [0 0 400 600] /CropBox [40 50 300 400]", "")]
  [InlineData("/MediaBox [0 0 400 600] /CropBox [40 50 300 400] /Rotate 180", "")]
  [InlineData("", "/MediaBox [0 0 400 600] /Rotate 90")]
  [InlineData("", "/MediaBox [0 0 400 600] /CropBox [40 50 300 400]")]
  public void CreatePagePdf_PageGeometryOnThePageOrInherited_LooksTheSame(string onPage, string onPageTree)
  {
    // The font is always inherited: without the page tree's resources the word would be missing.
    byte[] pdf = TestFiles.RawPdf(
      "<< /Type /Catalog /Pages 2 0 R >>",
      $"<< /Type /Pages /Kids [3 0 R] /Count 1 /Resources << /Font << /F1 5 0 R >> >> {onPageTree} >>",
      $"<< /Type /Page /Parent 2 0 R /Contents 4 0 R {onPage} >>",
      TestFiles.RawStream(Drawing),
      Font);

    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    using (PdfPageRenderer page = PdfPageRenderer.Open(renderer.CreatePagePdf(0)))
    {
      Assert.Equal(renderer.SizeOf(0), page.SizeOf(0));
      AssertLooksTheSame(renderer, page);
    }
  }

  [Fact]
  public void CreatePagePdf_LinkAndFilledField_AreKeptAndTheValueIsShown()
  {
    byte[] pdf = TestFiles.RawPdf(
      "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [7 0 R] /DR << /Font << /F1 5 0 R >> >> /DA (/F1 24 Tf 0 g) >> >>",
      "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
      "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 600] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> /Annots [6 0 R 7 0 R] >>",
      TestFiles.RawStream(Drawing),
      Font,
      "<< /Type /Annot /Subtype /Link /Rect [60 80 180 140] /Border [0 0 0] /A << /S /URI /URI (https://example.com/synthetic) >> >>",
      "<< /Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (FILLED) /F 4 /DA (/F1 24 Tf 0 g) /Rect [60 400 260 440] /P 3 0 R /AP << /N 8 0 R >> >>",
      TestFiles.RawStream(
        "/Tx BMC q BT /F1 24 Tf 0 g 4 10 Td (FILLED) Tj ET Q EMC",
        "/Type /XObject /Subtype /Form /BBox [0 0 200 40] /Resources << /Font << /F1 5 0 R >> >>"));

    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      byte[] cut = renderer.CreatePagePdf(0);

      using (PdfDocument document = TestFiles.OpenPdf(cut))
      {
        PdfArray annotations = document.Pages[0].Elements.GetArray("/Annots") ?? throw new InvalidOperationException("No annotations.");
        Assert.Equal(2, annotations.Elements.Count);
        PdfDictionary link = annotations.Elements.GetDictionary(0) ?? throw new InvalidOperationException("No link.");
        PdfDictionary field = annotations.Elements.GetDictionary(1) ?? throw new InvalidOperationException("No field.");
        Assert.Equal("https://example.com/synthetic", link.Elements.GetDictionary("/A")?.Elements.GetString("/URI"));
        Assert.Equal(("name", "FILLED"), (field.Elements.GetString("/T"), field.Elements.GetString("/V")));
      }

      using (PdfPageRenderer page = PdfPageRenderer.Open(cut))
      {
        AssertLooksTheSame(renderer, page);
        // The field is at 60..260 × 400..440 points from the bottom of a 600-point page: nothing else is drawn there.
        using (SKBitmap bitmap = Render(page, 0))
        {
          Assert.Contains(
            Enumerable.Range(60, 200).SelectMany(x => Enumerable.Range(160, 40).Select(y => bitmap.GetPixel(x, y))),
            pixel => pixel.Red < 100);
        }
      }
    }
  }

  [Fact]
  public void CreatePagePdf_BrokenCrossReferenceTable_CutsEveryPage()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.PdfWithoutCrossReferences(3)))
    {
      Assert.Equal(3, renderer.PageCount);
      for (int index = 0; index < 3; index++)
      {
        Assert.Contains($"Synthetic page {index + 1}", Texts(renderer.CreatePagePdf(index)));
      }
    }
  }

  [Fact]
  public void CreatePagePdf_PageMissingFromTheFile_IsRejectedAsDamaged()
  {
    // The page tree counts two pages, but the second one's object doesn't exist.
    byte[] pdf = TestFiles.RawPdf(
      "<< /Type /Catalog /Pages 2 0 R >>",
      "<< /Type /Pages /Kids [3 0 R 9 0 R] /Count 2 >>",
      "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 600] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
      TestFiles.RawStream(Drawing),
      Font);

    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      Assert.Equal(2, renderer.PageCount);
      Assert.Contains("Synthetic", Texts(renderer.CreatePagePdf(0)));

      IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => renderer.CreatePagePdf(1));

      Assert.Equal(RenderLimits.DamagedPdfMessage, ex.Message);
    }
  }

  [Fact]
  public void CreatePagePdf_LockedAgainstEditing_CutsAPageWithoutTheLock()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.EditLockedPdf()))
    {
      byte[] cut = renderer.CreatePagePdf(1);

      Assert.Contains("Synthetic page 2", Texts(cut));
      Assert.False(TestFiles.Contains(cut, "/Encrypt"u8.ToArray()));
    }
  }

  [Fact]
  public void CreatePagePdf_OutOfOrderAndAfterRendering_CutsTheRightPages()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      foreach (int index in OutOfOrder)
      {
        Assert.Equal(index, Assert.Single(renderer.RenderImages([index], 64, 80)).SourceIndex);
        Assert.Contains($"Synthetic page {index + 1}", Texts(renderer.CreatePagePdf(index)));
      }
    }
  }

  [Fact]
  public void CreatePagePdf_WhileImagesAreBeingRendered_CutsThePage()
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(TestFiles.Pdf(3)))
    {
      foreach ((int index, byte[] _) in renderer.RenderImages([0, 1, 2], 64, 80))
      {
        Assert.Contains($"Synthetic page {index + 1}", Texts(renderer.CreatePagePdf(index)));
      }
    }
  }

  [Fact]
  public async Task CreatePagePdf_SeveralThreads_TakeTurnsInPdfium()
  {
    // PDFium isn't thread-safe; without the shared gate this crashes the process or fails at random.
    byte[] pdf = TestFiles.Pdf(4);

    int[] pages = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
      () =>
      {
        using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
        {
          int cut = 0;
          foreach ((int index, byte[] _) in renderer.RenderImages([0, 1, 2, 3], 64, 80))
          {
            cut += Texts(renderer.CreatePagePdf(index)).Contains($"Synthetic page {index + 1}") ? 1 : 0;
          }

          return cut;
        }
      },
      TestContext.Current.CancellationToken)));

    Assert.All(pages, cut => Assert.Equal(4, cut));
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

  // The strings a page's content shows.
  private static List<string> Texts(byte[] pagePdf)
  {
    using (PdfDocument document = TestFiles.OpenPdf(pagePdf))
    {
      return Strings(ContentReader.ReadContent(Assert.Single(document.Pages.Cast<PdfPage>()))).ToList();
    }
  }

  private static IEnumerable<string> Strings(CObject item) => item switch
  {
    CString text => [text.Value],
    COperator op => op.Operands.SelectMany(Strings),
    CSequence sequence => sequence.SelectMany(Strings),
    _ => [],
  };

  // One pixel per point.
  private static SKBitmap Render(PdfPageRenderer renderer, int index)
  {
    PageSize size = renderer.SizeOf(index);
    return TestFiles.Decode(Assert.Single(renderer.RenderImages([index], (int)Math.Max(size.WidthPoints, size.HeightPoints), 95)).Jpeg);
  }

  // At most 0.1% of the pixels may differ (docs/benchmarks/ING-12.md: 0.05% on real pages), and the page isn't blank.
  private static void AssertLooksTheSame(PdfPageRenderer original, PdfPageRenderer cut)
  {
    using (SKBitmap expected = Render(original, 0))
    using (SKBitmap actual = Render(cut, 0))
    {
      Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
      SKColor[] before = expected.Pixels;
      SKColor[] after = actual.Pixels;
      Assert.Contains(before, p => TestFiles.IsNear(p, SKColors.Blue));
      Assert.Contains(before, p => TestFiles.IsNear(p, SKColors.Black, 60));
      Assert.InRange(before.Zip(after).Count(p => !TestFiles.IsNear(p.First, p.Second)), 0, before.Length / 1000);
    }
  }
}