using System.Text;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion;

/// <summary>Fakes a two-page document with placeholder renditions (not real images or PDFs). Replace with a real splitter (ING-1).</summary>
public sealed class MockDocumentSplitter : IDocumentSplitter
{
  /// <summary>The number of pages every document is said to have.</summary>
  public const int PageCount = 2;

  public async Task<IReadOnlyList<PageRenditions>> SplitDocumentAsync(Stream fileStream, string fileName, CancellationToken ct = default)
  {
    List<PageRenditions> pages = [];

    for (int i = 0; i < PageCount; i++)
    {
      int sourceIndex = i;
      pages.Add(new PageRenditions(
        ImageExtension: ".png",
        OpenPreviewAsync: _ => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes($"Preview of page {sourceIndex} of {fileName}"))),
        OpenThumbnailAsync: _ => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes($"Thumbnail of page {sourceIndex}"))),
        OpenPageAsync: _ => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes($"%PDF-1.4 page {sourceIndex} of {fileName}"))),
        Text: SyntheticText(sourceIndex, fileName)));
    }

    await Task.Delay(10, ct); // Simulate some work
    return pages;
  }

  /// <summary>
  /// The placeholder text of a page until OCR exists (ING-3). It holds the file name, so a search for
  /// a word of the name also finds the upload's child pages.
  /// </summary>
  /// <param name="sourceIndex">The 0-based page index.</param>
  /// <param name="fileName">The uploaded file name.</param>
  public static string SyntheticText(int sourceIndex, string fileName) =>
    $"Synthetic page text: page {sourceIndex + 1} of {PageCount} of {fileName}.";
}