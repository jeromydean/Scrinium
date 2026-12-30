using System.Net;
using System.Net.Http.Headers;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Ingestion;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Containers.Tests;

// ING-3a: OCR through the real Tika and its OCR preset, with the dev stack's settings. Speed and quality were measured
// in docs/benchmarks/ING-3.md; the hOCR output and the text layer (VIEW-2) in docs/benchmarks/VIEW-2.md.
public sealed class TikaOcrTests
{
  private static readonly string[] EnglishLines =
  [
    "Scrinium synthetic scan for the recognition test.",
    "The quarterly maintenance report lists seven pumps",
    "and one compressor inspected in March.",
  ];

  private static readonly string[] EnglishWords = ["synthetic", "quarterly", "maintenance", "compressor", "March"];

  private static readonly string[] GermanLines =
  [
    "Die Prüfung der Heizungsanlage ergab drei undichte Ventile.",
    "Größere Schäden wurden nicht festgestellt.",
  ];

  private static readonly string[] GermanWords = ["Prüfung", "Heizungsanlage", "Größere", "Schäden"];

  private readonly TikaFixture _tika;

  public TikaOcrTests(TikaFixture tika)
  {
    _tika = tika;
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScannedPage_ReturnsItsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;

    string? text = await RecognizeAsync(SyntheticScans.Page(EnglishLines), ct);

    AssertHasWords(EnglishWords, text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_PageCutOutOfAScan_ReturnsOnlyThatPagesText()
  {
    // ING-13: Tika gets the page PDFs PDFium cuts out of an upload.
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] cut;
    using (PdfPageRenderer scan = PdfPageRenderer.Open(SyntheticScans.Document([["A cover sheet about bicycles"], EnglishLines])))
    {
      cut = scan.CreatePagePdf(1);
    }

    string? text = await RecognizeAsync(cut, ct);

    AssertHasWords(EnglishWords, text);
    Assert.DoesNotContain("bicycles", text, StringComparison.OrdinalIgnoreCase);
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScanTurnedSideways_ReturnsItsText()
  {
    // The spike found Tesseract's default page segmentation (with osd) turns such pages without any setting.
    CancellationToken ct = TestContext.Current.CancellationToken;

    string? text = await RecognizeAsync(SyntheticScans.Page(EnglishLines, 90), ct);

    AssertHasWords(EnglishWords, text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScanUpsideDown_ReturnsItsText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;

    string? text = await RecognizeAsync(SyntheticScans.Page(EnglishLines, 180), ct);

    AssertHasWords(EnglishWords, text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_GermanScan_KeepsUmlautsAndEszett()
  {
    // The preset reads eng+deu; with eng alone the spike lost every umlaut.
    CancellationToken ct = TestContext.Current.CancellationToken;

    string? text = await RecognizeAsync(SyntheticScans.Page(GermanLines), ct);

    AssertHasWords(GermanWords, text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_BlankScan_ReturnsEmpty()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;

    string? text = await RecognizeAsync(SyntheticScans.Blank(), ct);

    Assert.Equal(string.Empty, text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_PdfWithATextLayer_ReadsThePageAsAnImage()
  {
    // The preset OCRs every page it gets, text layer or not; the Ocr stage decides which pages to send (ING-3b).
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = SyntheticPdf.CreateDocument([["Scrinium synthetic text layer", "layerword"]]);

    string? text = await RecognizeAsync(pdf, ct);

    AssertHasWords(["synthetic", "layerword"], text);
  }

  [ContainerFact]
  public async Task RecognizeAsync_FourAtOnceOnAFullTika_AllReturnTheirText()
  {
    // ISSUE-18: with one fork and a short wait Tika answers 429 to the others; the client asks again until each is read.
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] page = SyntheticScans.Page(EnglishLines);
    await using (IContainer container = await TikaFixture.StartAsync(TikaFixture.ConfigWithOneFork(TimeSpan.FromMilliseconds(500)), ct))
    {
      Uri tika = TikaFixture.UrlOf(container);
      using (HttpClient client = new() { BaseAddress = tika })
      {
        // Plain requests first, so the test fails if this Tika is never full.
        HttpStatusCode[] answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SendPlainAsync(client, page, ct)));
        Assert.Contains(HttpStatusCode.TooManyRequests, answers);
      }

      OcrPage?[] pages = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RecognizePageAsync(tika, page, ct)));

      Assert.All(pages, p => AssertHasWords(EnglishWords, p?.Text));
    }
  }

  private static async Task<HttpStatusCode> SendPlainAsync(HttpClient client, byte[] page, CancellationToken ct)
  {
    using (ByteArrayContent content = new(page))
    {
      content.Headers.ContentType = new MediaTypeHeaderValue(ContentTypes.Pdf);
      using (HttpResponseMessage response = await client.PutAsync(new Uri(TikaOcr.OcrPath, UriKind.Relative), content, ct))
      {
        return response.StatusCode;
      }
    }
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScannedPage_ReturnsWordBoxesInsideThePageImage()
  {
    // VIEW-2: the preset answers hOCR; the page image is the page rendered at 300 DPI.
    CancellationToken ct = TestContext.Current.CancellationToken;

    OcrPage? page = await RecognizePageAsync(SyntheticScans.Page(EnglishLines), ct);

    Assert.NotNull(page);
    Assert.InRange(page.Width, 2400, 2600); // A4 or Letter width at 300 DPI.
    List<OcrWord> words = page.Lines.SelectMany(l => l.Words).ToList();
    Assert.Contains(words, w => w.Text.Equals("quarterly", StringComparison.OrdinalIgnoreCase));
    Assert.All(words, w => Assert.True(
      w.Box.Left >= 0 && w.Box.Top >= 0 && w.Box.Right <= page.Width && w.Box.Bottom <= page.Height && w.Box.Width > 0 && w.Box.Height > 0,
      $"{w.Text} {w.Box} lies outside the page."));
    Assert.All(page.Lines, l => Assert.Equal(0, l.TextAngle));
  }

  [ContainerFact]
  public async Task OcrTextLayer_ScannedPage_TikaReadsTheWordsBackFromThePagePdf()
  {
    // VIEW-2 end to end: the words OCR read, written as invisible text, come back as the page's text layer.
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] scan = SyntheticScans.Page(EnglishLines);
    OcrPage? page = await RecognizePageAsync(scan, ct);
    Assert.NotNull(page);

    byte[] layered = OcrTextLayer.Apply(scan, page);

    Assert.Equal(string.Empty, await ExtractTextLayerAsync(scan, ct));
    string text = await ExtractTextLayerAsync(layered, ct);
    AssertHasWords(EnglishWords, text);
    Assert.Contains("quarterly maintenance report", text, StringComparison.OrdinalIgnoreCase);
  }

  [ContainerFact]
  public Task PageStraightener_ScanTiltedLeft_IsReadThroughItsCopy() => AssertReadThroughItsCopyAsync(20);

  [ContainerFact]
  public Task PageStraightener_ScanTiltedRight_IsReadThroughItsCopy() => AssertReadThroughItsCopyAsync(-12);

  [ContainerFact]
  public Task PageStraightener_ScanOnItsSideAndTilted_IsReadThroughItsCopy() => AssertReadThroughItsCopyAsync(110);

  // The next four check what OcrReadQuality and StraightenedPage take from Tesseract's answer, so that a new Tika image
  // that reports it differently fails here instead of silently never (or always) reading pages twice.
  [ContainerFact]
  public async Task NeedsStraightening_UprightScan_IsFalse()
  {
    OcrPage? page = await RecognizePageAsync(SyntheticScans.Page(EnglishLines), TestContext.Current.CancellationToken);

    Assert.False(OcrReadQuality.NeedsStraightening(page));
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScanTiltedSlightly_ReportsTheSlopeOfItsLines()
  {
    OcrPage? page = await RecognizePageAsync(SyntheticScans.Page(EnglishLines, tilt: 4), TestContext.Current.CancellationToken);

    Assert.NotNull(page);
    Assert.NotEmpty(page.Lines);
    Assert.All(page.Lines, l => Assert.InRange(Math.Atan(Math.Abs(l.BaselineSlope)) * 180 / Math.PI, 3, 5));
    Assert.True(OcrReadQuality.NeedsStraightening(page));
  }

  [ContainerFact]
  public async Task RecognizeAsync_ScanTurnedSideways_ReportsSidewaysLines()
  {
    OcrPage? page = await RecognizePageAsync(SyntheticScans.Page(EnglishLines, 90), TestContext.Current.CancellationToken);

    Assert.NotNull(page);
    Assert.NotEmpty(page.Lines);
    Assert.All(page.Lines, l => Assert.True(l.TextAngle is 90 or 270, $"The text angle is {l.TextAngle}."));
    Assert.True(OcrReadQuality.NeedsStraightening(page));
  }

  [ContainerFact]
  public async Task PlaceOnPage_ScanTiltedLeft_PutsTheFirstWordWhereItWasDrawn()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    StraightenedPage copy = Straighten(SyntheticScans.Tilted(EnglishLines, 20));
    OcrPage? read = await RecognizePageAsync(copy.Pdf, ct);
    Assert.NotNull(read);

    OcrPage page = copy.PlaceOnPage(read);

    Assert.InRange(page.SkewDegrees, 19.5, 20.5);
    OcrWord word = page.Lines.SelectMany(l => l.Words).First(w => w.Text.Equals("Scrinium", StringComparison.OrdinalIgnoreCase));
    SKPoint start = SyntheticScans.TiltedTextStart(page.Width, page.Height);
    Assert.InRange(word.Box.Left, start.X - 15, start.X + 15); // 15 pixels at 300 DPI are 1.3 mm.
    Assert.InRange(word.Box.Bottom, start.Y - 15, start.Y + 15);
  }

  // ING-10: on the straightened copy Tesseract finds every word, and they go back onto the scan. What it reads on the
  // tilted scan itself isn't asserted: a newer Tesseract may read more there, and the copy must still win.
  private async Task AssertReadThroughItsCopyAsync(float degrees)
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] scan = SyntheticScans.Tilted(EnglishLines, degrees);
    OcrPage? asUploaded = await RecognizePageAsync(scan, ct);
    Assert.True(OcrReadQuality.NeedsStraightening(asUploaded));

    StraightenedPage copy = Straighten(scan);
    OcrPage? read = await RecognizePageAsync(copy.Pdf, ct);

    Assert.NotNull(read);
    Assert.InRange(read.Width, copy.ImageWidth - 2, copy.ImageWidth + 2); // The copy's PDF renders pixel for pixel.
    OcrPage page = copy.PlaceOnPage(read);
    AssertHasWords(EnglishWords, page.Text);
    Assert.True(OcrReadQuality.PrefersStraightened(asUploaded, page));
    byte[] layered = OcrTextLayer.Apply(scan, page);
    // PDFBox starts new lines inside tilted text ("Scri\nnium"), so only the letters and their order are compared.
    string layer = await ExtractTextLayerAsync(layered, ct);
    AssertHasWords(EnglishWords, string.Concat(layer.Where(c => !char.IsWhiteSpace(c))));
  }

  private static StraightenedPage Straighten(byte[] pagePdf)
  {
    DirectoryInfo output = Directory.CreateTempSubdirectory("scrinium-straighten-");
    try
    {
      StraightenedPageFile? file = PageStraightener.Run(pagePdf, output.FullName).Straightened;
      Assert.NotNull(file);
      return new StraightenedPage(File.ReadAllBytes(Path.Combine(output.FullName, file.File)), file.SkewDegrees, file.ImageWidth, file.ImageHeight, file.PageWidth, file.PageHeight);
    }
    finally
    {
      output.Delete(recursive: true);
    }
  }

  private static void AssertHasWords(IEnumerable<string> words, string? text)
  {
    Assert.NotNull(text);
    foreach (string word in words)
    {
      Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
    }
  }

  private async Task<string?> RecognizeAsync(byte[] page, CancellationToken ct) => (await RecognizePageAsync(page, ct))?.Text;

  private async Task<OcrPage?> RecognizePageAsync(byte[] page, CancellationToken ct) =>
    await RecognizePageAsync(await _tika.BaseUrlAsync(ct), page, ct);

  private static async Task<OcrPage?> RecognizePageAsync(Uri tika, byte[] page, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = tika })
    using (MemoryStream input = new(page))
    {
      TikaOcr ocr = new(client, TimeProvider.System, NullLogger<TikaOcr>.Instance);
      return await ocr.RecognizeAsync(input, ct);
    }
  }

  private async Task<string> ExtractTextLayerAsync(byte[] pdf, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(pdf))
    {
      TikaExtractor extractor = new(client, TimeProvider.System, NullLogger<TikaExtractor>.Instance);
      IReadOnlyList<string>? pages = await extractor.ExtractPageTextsAsync(input, ct);
      Assert.NotNull(pages);
      return Assert.Single(pages);
    }
  }
}