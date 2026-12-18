using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

public class MockDocumentSplitterTests
{
  [Fact]
  public async Task SplitDocumentAsync_AnyFile_GivesEachPageSyntheticTextWithTheFileName()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync("invoice-acme.pdf");

    Assert.Equal(
      [
        "Synthetic page text: page 1 of 2 of invoice-acme.pdf.",
        "Synthetic page text: page 2 of 2 of invoice-acme.pdf.",
      ],
      pages.Select(p => p.Text));
  }

  [Fact]
  public async Task SplitDocumentAsync_AnyFile_GivesEachPageAValidPdfNamingFileAndPage()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync("invoice-acme.pdf");

    Assert.Equal(2, pages.Count);
    for (int i = 0; i < pages.Count; i++)
    {
      string text = PdfStructure.AssertValid(await ReadAsync(pages[i].OpenPageAsync));
      Assert.Equal(
        ["invoice-acme.pdf", $"Page {i + 1} of 2", "Synthetic page from MockDocumentSplitter \\(no real rendering yet\\)."],
        PdfStructure.ShownStrings(text));
    }
  }

  [Fact]
  public async Task SplitDocumentAsync_AnyFile_GivesValidPngPreviewsAndThumbnailsOfTheirSizes()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync("scan.tif");

    foreach (PageRenditions page in pages)
    {
      Assert.Equal(".png", page.ImageExtension);
      PngImage preview = PngStructure.AssertValid(await ReadAsync(page.OpenPreviewAsync));
      PngImage thumbnail = PngStructure.AssertValid(await ReadAsync(page.OpenThumbnailAsync));
      Assert.Equal((600, 848), (preview.Width, preview.Height));
      Assert.Equal((150, 212), (thumbnail.Width, thumbnail.Height));
    }
  }

  [Fact]
  public async Task SplitDocumentAsync_TwoPages_HaveDifferentlyColoredPreviews()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync("a.pdf");

    PngImage first = PngStructure.AssertValid(await ReadAsync(pages[0].OpenPreviewAsync));
    PngImage second = PngStructure.AssertValid(await ReadAsync(pages[1].OpenPreviewAsync));
    Assert.NotEqual(first.Pixel(300, 424), second.Pixel(300, 424));
  }

  [Fact]
  public async Task SplitDocumentAsync_RenditionOpenedTwice_GivesIndependentStreamsWithEqualBytes()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync("a.pdf");

    using (Stream first = await pages[0].OpenPageAsync(TestContext.Current.CancellationToken))
    using (Stream second = await pages[0].OpenPageAsync(TestContext.Current.CancellationToken))
    {
      Assert.NotSame(first, second);
      Assert.False(first.CanWrite);
      byte[] firstBytes = await ReadAllAsync(first);
      Assert.Equal(0, second.Position);
      Assert.Equal(firstBytes, await ReadAllAsync(second));
    }
  }

  [Fact]
  public async Task SplitDocumentAsync_FileNameWithSpecialCharacters_StillGivesAValidPdf()
  {
    IReadOnlyList<PageRenditions> pages = await SplitAsync(@"Rechnung (März)\ü.pdf");

    string text = PdfStructure.AssertValid(await ReadAsync(pages[0].OpenPageAsync));
    Assert.Equal(@"Rechnung \(M?rz\)\\?.pdf", PdfStructure.ShownStrings(text)[0]);
  }

  private static async Task<IReadOnlyList<PageRenditions>> SplitAsync(string fileName)
  {
    using (MemoryStream stream = new(new byte[16]))
    {
      return await new MockDocumentSplitter().SplitDocumentAsync(stream, fileName, TestContext.Current.CancellationToken);
    }
  }

  private static async Task<byte[]> ReadAsync(Func<CancellationToken, Task<Stream>> open)
  {
    using (Stream stream = await open(TestContext.Current.CancellationToken))
    {
      return await ReadAllAsync(stream);
    }
  }

  private static async Task<byte[]> ReadAllAsync(Stream stream)
  {
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, TestContext.Current.CancellationToken);
      return copy.ToArray();
    }
  }
}