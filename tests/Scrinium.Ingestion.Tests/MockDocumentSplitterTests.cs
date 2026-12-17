using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

public class MockDocumentSplitterTests
{
  [Fact]
  public async Task SplitDocumentAsync_AnyFile_GivesEachPageSyntheticTextWithTheFileName()
  {
    MockDocumentSplitter splitter = new();

    using (MemoryStream stream = new(new byte[16]))
    {
      IReadOnlyList<PageRenditions> pages = await splitter.SplitDocumentAsync(stream, "invoice-acme.pdf", TestContext.Current.CancellationToken);

      Assert.Equal(
        [
          "Synthetic page text: page 1 of 2 of invoice-acme.pdf.",
          "Synthetic page text: page 2 of 2 of invoice-acme.pdf.",
        ],
        pages.Select(p => p.Text));
    }
  }
}