using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Containers.Tests;

// ING-3a: OCR through the real Tika and its OCR preset, with the dev stack's settings. Speed and quality were measured
// in docs/benchmarks/ING-3.md.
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

  private static void AssertHasWords(IEnumerable<string> words, string? text)
  {
    Assert.NotNull(text);
    foreach (string word in words)
    {
      Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
    }
  }

  private async Task<string?> RecognizeAsync(byte[] page, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(page))
    {
      TikaOcr ocr = new(client, NullLogger<TikaOcr>.Instance);
      return await ocr.RecognizeAsync(input, ct);
    }
  }
}