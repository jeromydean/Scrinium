using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

public sealed class OcrTextLayerTests
{
  // A Letter page (612 × 792 pt) OCR'd at 300 DPI is 2550 × 3300 pixels: 0.24 pt per pixel.
  private const int Width = 2550;
  private const int Height = 3300;
  private const double Precision = 0.01;

  // "Invoice" on a line whose baseline is 7 pixels above the line box's bottom (440): y = 433 px.
  private static readonly OcrLine InvoiceLine = new(
    new OcrBox(300, 400, 1200, 440),
    0,
    -7,
    38,
    0,
    [new OcrWord("Invoice", new OcrBox(300, 400, 520, 433), 96), new OcrWord("4711", new OcrBox(540, 400, 640, 433), 95)]);

  [Fact]
  public void Apply_UprightPage_PutsTheWordOnItsBaselineInUserSpace()
  {
    byte[] pdf = PagePdf(612, 792);

    byte[] layered = OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, [InvoiceLine]));

    // x = 300 px × 0.24 = 72; y = 792 − 433 px × 0.24 = 688.08.
    AssertMatrix(Words(layered)[0], 1, 0, 0, 1, 72, 688.08);
  }

  [Theory]
  [InlineData(90, 0, 1, -1, 0, 103.92, 72)]
  [InlineData(180, -1, 0, 0, -1, 540, 103.92)]
  [InlineData(270, 0, -1, 1, 0, 508.08, 720)]
  public void Apply_RotatedPage_TurnsTheMappingByTheRotation(int rotate, double a, double b, double c, double d, double x, double y)
  {
    // Tika renders the displayed page, so a page turned by 90 or 270 degrees is OCR'd as a landscape image.
    byte[] pdf = PagePdf(612, 792, rotate: rotate);
    bool landscape = rotate is 90 or 270;
    OcrPage page = new(landscape ? Height : Width, landscape ? Width : Height, [InvoiceLine]);

    byte[] layered = OcrTextLayer.Apply(pdf, page);

    AssertMatrix(Words(layered)[0], a, b, c, d, x, y);
  }

  [Theory]
  [InlineData(0, 20, 0.93969, 0.34202, -13.785, 590.433)]
  [InlineData(0, -20, 0.93969, -0.34202, 186.009, 750.498)]
  [InlineData(90, -20, 0.34202, 0.93969, 5.293, 160.655)]
  public void Apply_TiltedPage_TurnsTheWordByTheSkewAroundThePagesCenter(int rotate, double skew, double cos, double sin, double x, double y)
  {
    // The word starts at (300, 433) px of the upright text. Turned by the skew around the image's center, that point
    // is where the word starts on the page as displayed; /Rotate then applies as on any page.
    byte[] pdf = PagePdf(612, 792, rotate: rotate);
    bool landscape = rotate is 90 or 270;
    OcrPage page = new(landscape ? Height : Width, landscape ? Width : Height, [InvoiceLine], skew);

    byte[] layered = OcrTextLayer.Apply(pdf, page);

    AssertMatrix(Words(layered)[0], cos, sin, -sin, cos, x, y);
  }

  [Fact]
  public void Apply_OffsetCropBox_MapsOntoTheCropBox()
  {
    byte[] pdf = PagePdf(700, 900, crop: new PdfRectangle(new XPoint(50, 60), new XPoint(662, 852)));

    byte[] layered = OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, [InvoiceLine]));

    AssertMatrix(Words(layered)[0], 1, 0, 0, 1, 122, 748.08);
  }

  [Theory]
  [InlineData(0, false, 1, 0, 0, 1, 72, 688.08)]
  [InlineData(90, false, 0, 1, -1, 0, 103.92, 72)]
  [InlineData(270, false, 0, -1, 1, 0, 508.08, 720)]
  [InlineData(0, true, 1, 0, 0, 1, 122, 748.08)]
  public void Apply_PageCutByPdfium_PutsTheWordWhereItIsOnTheOriginalPage(int rotate, bool cropped, double a, double b, double c, double d, double x, double y)
  {
    byte[] pdf = cropped
      ? PagePdf(700, 900, rotate, new PdfRectangle(new XPoint(50, 60), new XPoint(662, 852)))
      : PagePdf(612, 792, rotate);
    byte[] cut;
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      cut = renderer.CreatePagePdf(0);
    }

    bool landscape = rotate is 90 or 270;
    byte[] layered = OcrTextLayer.Apply(cut, new OcrPage(landscape ? Height : Width, landscape ? Width : Height, [InvoiceLine]));

    Assert.True(OcrTextLayer.HasLayer(layered));
    AssertMatrix(Words(layered)[0], a, b, c, d, x, y);
    Assert.Equal(Render(cut), Render(layered));
  }

  [Fact]
  public void Apply_LineWithTextAngle90_RunsTheWordUpFromTheBoxsBottomRight()
  {
    OcrLine sideways = new(new OcrBox(2400, 600, 2440, 1200), 0, 0, 30, 90, [new OcrWord("Sideways", new OcrBox(2400, 900, 2440, 1200), 90)]);
    byte[] pdf = PagePdf(612, 792);

    byte[] layered = OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, [sideways]));

    // Start at (2440, 1200) px: x = 585.6, y = 792 − 288 = 504; the text runs up the page.
    AssertMatrix(Words(layered)[0], 0, 1, -1, 0, 585.6, 504);
  }

  [Fact]
  public void Apply_Words_AreInvisibleTextInTheGlyphlessFont()
  {
    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [InvoiceLine]));

    List<COperator> operators = Operators(layered);
    COperator renderMode = Assert.Single(operators, o => o.OpCode.Name == "Tr");
    Assert.Equal(3, Number(renderMode.Operands[0]));
    Assert.All(operators.Where(o => o.OpCode.Name == "Tf"), o => Assert.Equal(OcrTextLayer.FontResourceName, ((CName)o.Operands[0]).Name));
    using (PdfDocument document = PdfReader.Open(new MemoryStream(layered), PdfDocumentOpenMode.Import))
    {
      PdfDictionary? font = document.Pages[0].Resources.Elements.GetDictionary("/Font")?.Elements.GetDictionary(OcrTextLayer.FontResourceName);
      Assert.NotNull(font);
      Assert.Equal("/Type0", font.Elements.GetName("/Subtype"));
      Assert.Equal("/Identity-H", font.Elements.GetName("/Encoding"));
    }
  }

  [Fact]
  public void Apply_NearWords_StretchTheTrailingSpaceToTheNextWord()
  {
    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [InvoiceLine]));

    Assert.Equal(["Invoice ", "4711"], Texts(layered));
  }

  [Fact]
  public void Apply_WordFarFromTheNext_EndsAtItsOwnBox()
  {
    // A gap of 500 px on a 40 px line: wider than 1.5 line heights.
    OcrLine line = InvoiceLine with { Words = [InvoiceLine.Words[0], new OcrWord("4711", new OcrBox(1020, 400, 1120, 433), 95)] };

    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [line]));

    Assert.Equal(["Invoice", "4711"], Texts(layered));
    // 220 px × 0.24 = 52.8 pt for 7 glyphs of 0.5 em at 38 px × 0.24 = 9.12 pt: Tz = 100 × 52.8 / (7 × 0.5 × 9.12).
    Assert.Equal(165.41, Number(Operators(layered).First(o => o.OpCode.Name == "Tz").Operands[0]), Precision);
  }

  [Theory]
  [InlineData("|", 30, false)]
  [InlineData(")", 49, false)]
  [InlineData("|", 50, true)]
  [InlineData("a", 10, true)]
  [InlineData("7", 0, true)]
  public void Apply_WordWithoutLetterOrDigit_IsWrittenOnlyWithEnoughConfidence(string text, int confidence, bool written)
  {
    OcrLine line = InvoiceLine with { Words = [InvoiceLine.Words[0], new OcrWord(text, new OcrBox(540, 400, 560, 433), confidence)] };

    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [line]));

    Assert.Equal(written ? 2 : 1, Words(layered).Count);
  }

  [Fact]
  public void Apply_JunkWordBetweenWords_NextWordIsTheOneAfterIt()
  {
    OcrLine line = InvoiceLine with
    {
      Words = [InvoiceLine.Words[0], new OcrWord("|", new OcrBox(530, 400, 535, 433), 20), InvoiceLine.Words[1]],
    };

    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [line]));

    Assert.Equal(["Invoice ", "4711"], Texts(layered));
  }

  [Fact]
  public void Apply_Page_RendersExactlyAsBefore()
  {
    byte[] pdf = PagePdf(612, 792);

    byte[] layered = OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, [InvoiceLine]));

    Assert.Equal(Render(pdf), Render(layered));
  }

  [Fact]
  public void Apply_ManyWords_AddsLessThanFiveKilobytesAndTwentyBytesAWord()
  {
    List<OcrLine> lines = [];
    for (int l = 0; l < 20; l++)
    {
      int top = 200 + (l * 60);
      lines.Add(new OcrLine(
        new OcrBox(300, top, 2300, top + 40),
        0,
        -7,
        38,
        0,
        Enumerable.Range(0, 10).Select(w => new OcrWord("word" + w, new OcrBox(300 + (w * 200), top, 450 + (w * 200), top + 33), 90)).ToList()));
    }

    byte[] pdf = PagePdf(612, 792);

    byte[] layered = OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, lines));

    Assert.InRange(layered.Length - pdf.Length, 1, 5 * 1024 + (20 * 200));
  }

  [Fact]
  public void Apply_PageThatAlreadyHasTheLayer_ReturnsItUnchanged()
  {
    byte[] layered = OcrTextLayer.Apply(PagePdf(612, 792), new OcrPage(Width, Height, [InvoiceLine]));

    byte[] again = OcrTextLayer.Apply(layered, new OcrPage(Width, Height, [InvoiceLine]));

    Assert.Same(layered, again);
    Assert.True(OcrTextLayer.HasLayer(layered));
  }

  [Fact]
  public void HasLayer_PageWithoutTheLayer_IsFalse()
  {
    Assert.False(OcrTextLayer.HasLayer(PagePdf(612, 792)));
  }

  [Fact]
  public void Apply_NoWordsToWrite_ReturnsThePageUnchanged()
  {
    byte[] pdf = PagePdf(612, 792);
    OcrLine junk = InvoiceLine with { Words = [new OcrWord("|", new OcrBox(300, 400, 310, 433), 10)] };

    Assert.Same(pdf, OcrTextLayer.Apply(pdf, OcrPage.Empty));
    Assert.Same(pdf, OcrTextLayer.Apply(pdf, new OcrPage(Width, Height, [junk])));
    Assert.Same(pdf, OcrTextLayer.Apply(pdf, new OcrPage(0, 0, [InvoiceLine])));
  }

  [Fact]
  public void Apply_NotAPdf_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OcrTextLayer.Apply([1, 2, 3], new OcrPage(Width, Height, [InvoiceLine])));
  }

  [Fact]
  public void Apply_TwoPagePdf_ThrowsArgumentException()
  {
    byte[] twoPages;
    using (PdfDocument document = new())
    {
      document.AddPage();
      document.AddPage();
      using (MemoryStream output = new())
      {
        document.Save(output);
        twoPages = output.ToArray();
      }
    }

    Assert.Throws<ArgumentException>(() => OcrTextLayer.Apply(twoPages, new OcrPage(Width, Height, [InvoiceLine])));
  }

  [Fact]
  public void Apply_Null_ThrowsArgumentNull()
  {
    Assert.Throws<ArgumentNullException>(() => OcrTextLayer.Apply(null!, OcrPage.Empty)); // Null is the case under test.
    Assert.Throws<ArgumentNullException>(() => OcrTextLayer.Apply(PagePdf(612, 792), null!)); // Null is the case under test.
  }

  [Fact]
  public void OcrTextLayerWriter_Apply_WritesTheLayer()
  {
    byte[] layered = new OcrTextLayerWriter().Apply(PagePdf(612, 792), new OcrPage(Width, Height, [InvoiceLine]));

    Assert.True(OcrTextLayer.HasLayer(layered));
  }

  // A page with a grey box on it, so a render shows whether the page's own content moved.
  private static byte[] PagePdf(double width, double height, int rotate = 0, PdfRectangle? crop = null)
  {
    using (PdfDocument document = new())
    {
      PdfPage page = document.AddPage();
      page.Width = XUnit.FromPoint(width);
      page.Height = XUnit.FromPoint(height);
      using (XGraphics graphics = XGraphics.FromPdfPage(page))
      {
        graphics.DrawRectangle(XBrushes.Gray, 100, 150, 200, 80);
      }

      if (crop is not null)
      {
        page.Elements.SetRectangle("/CropBox", crop);
      }

      if (rotate != 0)
      {
        page.Elements.SetInteger("/Rotate", rotate);
      }

      using (MemoryStream output = new())
      {
        document.Save(output);
        return output.ToArray();
      }
    }
  }

  private static List<COperator> Operators(byte[] pdf)
  {
    using (PdfDocument document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import))
    {
      return Flatten(ContentReader.ReadContent(document.Pages[0])).ToList();
    }
  }

  private static IEnumerable<COperator> Flatten(CSequence sequence)
  {
    foreach (CObject item in sequence)
    {
      if (item is COperator op)
      {
        yield return op;
      }
      else if (item is CSequence inner)
      {
        foreach (COperator nested in Flatten(inner))
        {
          yield return nested;
        }
      }
    }
  }

  // The operands of each word's Tm.
  private static List<double[]> Words(byte[] pdf) =>
    Operators(pdf).Where(o => o.OpCode.Name == "Tm").Select(o => o.Operands.Select(Number).ToArray()).ToList();

  private static List<string> Texts(byte[] pdf) =>
    Operators(pdf)
      .Where(o => o.OpCode.Name == "Tj")
      .Select(o => Encoding.BigEndianUnicode.GetString(((CString)o.Operands[0]).Value.Select(c => (byte)c).ToArray()))
      .ToList();

  private static double Number(CObject operand) => operand switch
  {
    CInteger integer => integer.Value,
    CReal real => real.Value,
    _ => throw new InvalidOperationException($"Operand {operand} is not a number."),
  };

  private static void AssertMatrix(double[] matrix, double a, double b, double c, double d, double x, double y)
  {
    Assert.Equal(6, matrix.Length);
    Assert.Equal(a, matrix[0], Precision);
    Assert.Equal(b, matrix[1], Precision);
    Assert.Equal(c, matrix[2], Precision);
    Assert.Equal(d, matrix[3], Precision);
    Assert.Equal(x, matrix[4], Precision);
    Assert.Equal(y, matrix[5], Precision);
  }

  private static byte[] Render(byte[] pdf)
  {
    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      return renderer.RenderImages([0], 600, 90).Single().Jpeg;
    }
  }
}