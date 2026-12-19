using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Tests;

public sealed class MockFileMetadataExtractorTests
{
  private readonly MockFileMetadataExtractor _extractor = new();

  [Fact]
  public async Task ExtractAsync_AnyFile_ReturnsTheSyntheticPairsInOrder()
  {
    using (MemoryStream stream = new([1, 2, 3]))
    {
      IReadOnlyList<MetadataEntry> entries = await _extractor.ExtractAsync(stream, "Invoice 2026.pdf", ContentTypes.Pdf, TestContext.Current.CancellationToken);

      Assert.Equal(
        [
          new(FileMetadataKeys.Title, "Invoice 2026"),
          new(FileMetadataKeys.Author, "Synthetic Author"),
          new(FileMetadataKeys.Keyword, "synthetic"),
          new(FileMetadataKeys.Keyword, "scrinium"),
          new(FileMetadataKeys.Created, "2026-01-01T00:00:00Z"),
          new(FileMetadataKeys.CreatorApp, "MockFileMetadataExtractor"),
          new MetadataEntry("synthetic", "true"),
        ],
        entries);
    }
  }

  [Fact]
  public async Task ExtractAsync_FileNameWithoutExtension_TitleIsTheWholeName()
  {
    using (MemoryStream stream = new([1]))
    {
      IReadOnlyList<MetadataEntry> entries = await _extractor.ExtractAsync(stream, "scan", ContentTypes.Png, TestContext.Current.CancellationToken);

      Assert.Equal("scan", entries.Single(e => e.Key == FileMetadataKeys.Title).Value);
    }
  }

  [Fact]
  public async Task ExtractAsync_Output_PassesThePolicyUnchanged()
  {
    using (MemoryStream stream = new([1]))
    {
      IReadOnlyList<MetadataEntry> entries = await _extractor.ExtractAsync(stream, "a.pdf", ContentTypes.Pdf, TestContext.Current.CancellationToken);

      Assert.Equal(entries, FileMetadataPolicy.Apply(entries));
    }
  }

  [Fact]
  public async Task ExtractAsync_NullStream_ThrowsArgumentNullException()
  {
    await Assert.ThrowsAsync<ArgumentNullException>(() => _extractor.ExtractAsync(null!, "a.pdf", ContentTypes.Pdf, TestContext.Current.CancellationToken));
  }
}