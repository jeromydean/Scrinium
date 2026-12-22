using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Conversion.Gotenberg;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Containers.Tests;

// CONV-1a: the converter client against the real Gotenberg (LibreOffice). Pages are counted with the
// real splitter's PDF reader (PDFium), as the pipeline will.
public sealed class GotenbergConversionTests
{
  private static readonly string[] ThreePages = [SyntheticOfficeFiles.TextOf(1), SyntheticOfficeFiles.TextOf(2), SyntheticOfficeFiles.TextOf(3)];

  private readonly GotenbergFixture _gotenberg;

  public GotenbergConversionTests(GotenbergFixture gotenberg)
  {
    _gotenberg = gotenberg;
  }

  [ContainerFact]
  public async Task ConvertToPdfAsync_EachOfficeFormatWithThreePages_ReturnsAPdfWithThreePages()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (string Extension, byte[] File)[] files =
    [
      (".docx", SyntheticOfficeFiles.Docx(ThreePages)),
      (".xlsx", SyntheticOfficeFiles.Xlsx(ThreePages)),
      (".pptx", SyntheticOfficeFiles.Pptx(ThreePages)),
      (".odt", SyntheticOfficeFiles.Odt(ThreePages)),
      (".ods", SyntheticOfficeFiles.Ods(ThreePages)),
      (".odp", SyntheticOfficeFiles.Odp(ThreePages)),
    ];

    foreach ((string extension, byte[] file) in files)
    {
      await AssertConvertsAsync(file, extension, 3, ct);
    }
  }

  [ContainerFact]
  public async Task ConvertToPdfAsync_Rtf_ReturnsAPdfWithAPage()
  {
    await AssertConvertsAsync(SyntheticOfficeFiles.Rtf("Scrinium synthetic rtf"), ".rtf", 1, TestContext.Current.CancellationToken);
  }

  [ContainerFact]
  public async Task ConvertToPdfAsync_Utf8TextWithABom_ReturnsAPdfWithAPage()
  {
    byte[] file = SyntheticOfficeFiles.Txt("Scrinium synthetic caf\u00e9 na\u00efve", byteOrderMark: true);

    await AssertConvertsAsync(file, ".txt", 1, TestContext.Current.CancellationToken);
  }

  [ContainerFact]
  public async Task ConvertToPdfAsync_TruncatedDocx_IsRetryableBecauseGotenbergAnswers500()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    byte[] docx = SyntheticOfficeFiles.Docx(ThreePages);
    using (HttpClient client = new() { BaseAddress = await _gotenberg.BaseUrlAsync(ct) })
    using (MemoryStream input = new(docx[..(docx.Length / 2)]))
    {
      GotenbergDocumentConverter converter = new(client, NullLogger<GotenbergDocumentConverter>.Instance);

      // docs/benchmarks/CONV-1.md: a damaged file is a 500, not a 400. The stage retries it, then fails the job.
      await Assert.ThrowsAsync<ConversionFailedException>(() => converter.ConvertToPdfAsync(input, ".docx", ct));
    }
  }

  [ContainerFact]
  public async Task ConvertToPdfAsync_ExtensionLibreOfficeDoesNotImport_IsRejected()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = new() { BaseAddress = await _gotenberg.BaseUrlAsync(ct) })
    using (MemoryStream input = new(SyntheticOfficeFiles.Rtf("Scrinium synthetic rtf")))
    {
      GotenbergDocumentConverter converter = new(client, NullLogger<GotenbergDocumentConverter>.Instance);

      IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(() => converter.ConvertToPdfAsync(input, ".xyz", ct));

      Assert.Equal("The file could not be converted. It may be damaged or not a XYZ file.", ex.Message);
    }
  }

  private async Task AssertConvertsAsync(byte[] file, string extension, int expectedPages, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = await _gotenberg.BaseUrlAsync(ct) })
    using (MemoryStream input = new(file))
    {
      GotenbergDocumentConverter converter = new(client, NullLogger<GotenbergDocumentConverter>.Instance);

      using (ConvertedDocument result = await converter.ConvertToPdfAsync(input, extension, ct))
      {
        byte[] pdf = new byte[result.Length];
        await result.Content.ReadExactlyAsync(pdf, ct);

        Assert.Equal("%PDF-"u8.ToArray(), pdf[..5]);
        using (PdfPageRenderer pages = PdfPageRenderer.Open(pdf))
        {
          Assert.Equal(expectedPages, pages.PageCount);
        }
      }
    }
  }
}