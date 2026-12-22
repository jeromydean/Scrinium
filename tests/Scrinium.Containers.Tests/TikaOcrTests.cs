using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Ingestion;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Ingestion.Rendering;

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

  private static void AssertHasWords(IEnumerable<string> words, string? text)
  {
    Assert.NotNull(text);
    foreach (string word in words)
    {
      Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
    }
  }

  private async Task<string?> RecognizeAsync(byte[] page, CancellationToken ct) => (await RecognizePageAsync(page, ct))?.Text;

  private async Task<OcrPage?> RecognizePageAsync(byte[] page, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(page))
    {
      TikaOcr ocr = new(client, NullLogger<TikaOcr>.Instance);
      return await ocr.RecognizeAsync(input, ct);
    }
  }

  private async Task<string> ExtractTextLayerAsync(byte[] pdf, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(pdf))
    {
      TikaExtractor extractor = new(client, NullLogger<TikaExtractor>.Instance);
      IReadOnlyList<string>? pages = await extractor.ExtractPageTextsAsync(input, ct);
      Assert.NotNull(pages);
      return Assert.Single(pages);
    }
  }
}