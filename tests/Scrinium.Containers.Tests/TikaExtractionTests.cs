using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Containers.Tests;

// ING-5a: the extractor against the real Tika, with the dev stack's settings. What Tika answers for each kind of
// file was measured in docs/benchmarks/ING-5.md.
public sealed class TikaExtractionTests
{
  private const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

  private static readonly string[][] ThreePages =
  [
    ["Scrinium synthetic first page", "alphaword"],
    ["Scrinium synthetic second page", "betaword"],
    ["Scrinium synthetic third page", "gammaword"],
  ];

  private readonly TikaFixture _tika;

  public TikaExtractionTests(TikaFixture tika)
  {
    _tika = tika;
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_ThreePagePdf_ReturnsEachPagesText()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = SyntheticPdf.CreateDocument(ThreePages);

    IReadOnlyList<string>? pages = await ExtractPageTextsAsync(pdf, ct);

    Assert.NotNull(pages);
    Assert.Equal(3, pages.Count);
    for (int i = 0; i < 3; i++)
    {
      Assert.Contains(ThreePages[i][0], pages[i], StringComparison.Ordinal);
      Assert.Contains(ThreePages[i][1], pages[i], StringComparison.Ordinal);
      Assert.DoesNotContain(ThreePages[(i + 1) % 3][1], pages[i], StringComparison.Ordinal);
    }
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_PdfWithAnAttachedPdf_ReturnsOnlyItsOwnPages()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] attached = SyntheticPdf.CreateDocument([["attachedword one"], ["attachedword two"], ["attachedword three"]]);
    byte[] pdf = Modify(SyntheticPdf.CreateDocument([["outer one"], ["outer two"]]), document =>
    {
      using (MemoryStream attachment = new(attached))
      {
        document.AddEmbeddedFile("attached.pdf", attachment);
      }
    });

    IReadOnlyList<string>? pages = await ExtractPageTextsAsync(pdf, ct);

    Assert.NotNull(pages);
    Assert.Equal(2, pages.Count);
    Assert.All(pages, page => Assert.DoesNotContain("attachedword", page, StringComparison.Ordinal));
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_PageThatIsAPictureOfText_ReturnsAnEmptyTextBecauseOcrIsOff()
  {
    // OPS-6: Tika 4.x ignores the old X-Tika-OCRskipOcr header; docker/tika/tika-config.json turns OCR off (ING-3
    // turns it on for the pages that need it).
    CancellationToken ct = TestContext.Current.CancellationToken;

    IReadOnlyList<string>? pages = await ExtractPageTextsAsync(ScannedPdf("SCANNED OCRWORD"), ct);

    Assert.NotNull(pages);
    Assert.Equal([string.Empty], pages);
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_PdfThatNeedsAPasswordToOpen_ReturnsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = Modify(SyntheticPdf.CreateDocument(ThreePages), document =>
    {
      document.SecuritySettings.UserPassword = "synthetic-user";
      document.SecuritySettings.OwnerPassword = "synthetic-owner";
    });

    Assert.Null(await ExtractPageTextsAsync(pdf, ct));
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_JpegBytesSentAsAPdf_ReturnsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;

    Assert.Null(await ExtractPageTextsAsync(SyntheticGeoImages.Jpeg(), ct));
  }

  [ContainerFact]
  public async Task ExtractPageTextsAsync_TruncatedPdf_ReturnsThePagesTikaCouldRecover()
  {
    // docs/benchmarks/ING-5.md: Tika reads what it can of a damaged PDF (200, not 422). The Extract stage keeps the
    // texts only when the page count matches the splitter's (ING-5b).
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = SyntheticPdf.CreateDocument(ThreePages);

    IReadOnlyList<string>? pages = await ExtractPageTextsAsync(pdf[..(pdf.Length / 2)], ct);

    Assert.NotNull(pages);
    Assert.NotEqual(3, pages.Count);
  }

  [ContainerFact]
  public async Task ExtractAsync_DocxWithCoreProperties_ReturnsTheWellKnownKeysAfterThePolicy()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] docx = SyntheticOfficeFiles.Docx(
      ["Scrinium synthetic page 1"],
      "Synthetic Docx Title",
      "Synthetic Author",
      "alpha, beta; gamma",
      new DateTimeOffset(2025, 3, 4, 10, 20, 30, TimeSpan.FromHours(2)));

    IReadOnlyList<MetadataEntry> stored = FileMetadataPolicy.Apply(await ExtractAsync(docx, DocxType, ct));

    Assert.Contains(new MetadataEntry(FileMetadataKeys.Title, "Synthetic Docx Title"), stored);
    Assert.Contains(new MetadataEntry(FileMetadataKeys.Author, "Synthetic Author"), stored);
    Assert.Equal(["alpha", "beta", "gamma"], stored.Where(e => e.Key == FileMetadataKeys.Keyword).Select(e => e.Value));
    Assert.Contains(new MetadataEntry(FileMetadataKeys.Created, "2025-03-04T08:20:30Z"), stored);
    Assert.DoesNotContain(stored, e => e.Key == FileMetadataKeys.Subject);
    Assert.DoesNotContain(stored, e => e.Key.StartsWith("x-tika", StringComparison.Ordinal) || e.Key.StartsWith("content", StringComparison.Ordinal));
  }

  [ContainerFact]
  public async Task ExtractAsync_PdfWithAnInfoDictionary_ReturnsEachValueOnceUnderItsWellKnownKey()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = Modify(SyntheticPdf.CreateDocument(ThreePages), document =>
    {
      document.Info.Title = "Synthetic Title";
      document.Info.Author = "Synthetic Author";
      document.Info.Subject = "Synthetic Subject";
      document.Info.Keywords = "alpha, beta; gamma";
      document.Info.Creator = "Synthetic Creator App";
    });

    IReadOnlyList<MetadataEntry> stored = FileMetadataPolicy.Apply(await ExtractAsync(pdf, ContentTypes.Pdf, ct));

    Assert.Contains(new MetadataEntry(FileMetadataKeys.Title, "Synthetic Title"), stored);
    Assert.Contains(new MetadataEntry(FileMetadataKeys.Author, "Synthetic Author"), stored);
    Assert.Contains(new MetadataEntry(FileMetadataKeys.Subject, "Synthetic Subject"), stored);
    Assert.Contains(new MetadataEntry(FileMetadataKeys.CreatorApp, "Synthetic Creator App"), stored);
    Assert.Equal(["alpha", "beta", "gamma"], stored.Where(e => e.Key == FileMetadataKeys.Keyword).Select(e => e.Value));
    foreach (string value in new[] { "Synthetic Title", "Synthetic Author", "Synthetic Subject", "Synthetic Creator App" })
    {
      Assert.Single(stored, e => e.Value == value);
    }
  }

  [ContainerFact]
  public async Task ExtractAsync_ImagesWithGpsTags_StoreNoLocation()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (byte[] File, string Type)[] images = [(SyntheticGeoImages.Tiff(), "image/tiff"), (SyntheticGeoImages.Jpeg(), "image/jpeg")];

    foreach ((byte[] file, string type) in images)
    {
      IReadOnlyList<MetadataEntry> raw = await ExtractAsync(file, type, ct);
      IReadOnlyList<MetadataEntry> stored = FileMetadataPolicy.Apply(raw);

      Assert.Contains(raw, e => e.Key.StartsWith("geo.", StringComparison.Ordinal)); // Tika did read the position.
      Assert.Contains(stored, e => e.Value == SyntheticGeoImages.Make);
      Assert.DoesNotContain(stored, e => FileMetadataPolicy.IsLocationKey(e.Key));
      Assert.DoesNotContain(stored, e => e.Value.Contains("12.5", StringComparison.Ordinal) || e.Value.Contains("34.25", StringComparison.Ordinal));
      Assert.DoesNotContain(stored, e => e.Key.StartsWith("file_", StringComparison.Ordinal));
    }
  }

  [ContainerFact]
  public async Task ExtractAsync_PdfThatNeedsAPasswordToOpen_ReturnsEmpty()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] pdf = Modify(SyntheticPdf.CreateDocument(ThreePages), document =>
    {
      document.Info.Title = "Synthetic Title";
      document.SecuritySettings.UserPassword = "synthetic-user";
      document.SecuritySettings.OwnerPassword = "synthetic-owner";
    });

    Assert.Empty(await ExtractAsync(pdf, ContentTypes.Pdf, ct));
  }

  // A one-page PDF whose page is only a picture of the text, as a scanner makes it.
  private static byte[] ScannedPdf(string text)
  {
    byte[] png;
    using (SKBitmap bitmap = new(1200, 300))
    {
      using (SKCanvas canvas = new(bitmap))
      using (SKFont font = new(SKTypeface.Default, 72))
      using (SKPaint paint = new() { Color = SKColors.Black })
      {
        canvas.Clear(SKColors.White);
        canvas.DrawText(text, 40, 180, font, paint);
      }

      using (SKImage image = SKImage.FromBitmap(bitmap))
      using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
      {
        png = data.ToArray();
      }
    }

    using (PdfDocument document = new())
    using (MemoryStream output = new())
    {
      PdfPage page = document.AddPage();
      using (MemoryStream picture = new(png))
      using (XGraphics graphics = XGraphics.FromPdfPage(page))
      using (XImage image = XImage.FromStream(picture))
      {
        graphics.DrawImage(image, 20, 20, 560, 140);
      }

      document.Save(output);
      return output.ToArray();
    }
  }

  private static byte[] Modify(byte[] pdf, Action<PdfDocument> change)
  {
    using (MemoryStream input = new(pdf))
    using (PdfDocument document = PdfReader.Open(input, PdfDocumentOpenMode.Modify))
    using (MemoryStream output = new())
    {
      change(document);
      document.Save(output);
      return output.ToArray();
    }
  }

  private async Task<IReadOnlyList<string>?> ExtractPageTextsAsync(byte[] pdf, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(pdf))
    {
      TikaExtractor extractor = new(client, TimeProvider.System, NullLogger<TikaExtractor>.Instance);
      return await extractor.ExtractPageTextsAsync(input, ct);
    }
  }

  private async Task<IReadOnlyList<MetadataEntry>> ExtractAsync(byte[] file, string contentType, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _tika.BaseUrlAsync(ct) })
    using (MemoryStream input = new(file))
    {
      TikaExtractor extractor = new(client, TimeProvider.System, NullLogger<TikaExtractor>.Instance);
      return await extractor.ExtractAsync(input, "synthetic.bin", contentType, ct);
    }
  }
}