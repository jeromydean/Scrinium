using System.Globalization;
using Scrinium.Core.Interfaces;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion;

/// <summary>
/// Fakes a two-page document whatever the upload is. Each page gets real files: a single-page PDF
/// naming the file and page, and solid-color PNG preview and thumbnail images. Replace with a real
/// splitter (ING-1).
/// </summary>
public sealed class MockDocumentSplitter : IDocumentSplitter
{
  /// <summary>The number of pages every document is said to have.</summary>
  public const int PageCount = 2;

  /// <summary>The preview's size in pixels (A4 proportions).</summary>
  public const int PreviewWidth = 600;

  /// <inheritdoc cref="PreviewWidth"/>
  public const int PreviewHeight = 848;

  /// <summary>The thumbnail's size in pixels (A4 proportions).</summary>
  public const int ThumbnailWidth = 150;

  /// <inheritdoc cref="ThumbnailWidth"/>
  public const int ThumbnailHeight = 212;

  /// <summary>The note on every synthetic page.</summary>
  public const string SyntheticNote = "Synthetic page from MockDocumentSplitter (no real rendering yet).";

  // Page 1 light blue, page 2 light green; repeats if PageCount grows.
  private static readonly (byte Red, byte Green, byte Blue)[] PageColors = [(173, 216, 230), (144, 238, 144)];

  public async Task<IReadOnlyList<PageRenditions>> SplitDocumentAsync(Stream fileStream, string fileName, CancellationToken ct = default)
  {
    List<PageRenditions> pages = [];

    for (int i = 0; i < PageCount; i++)
    {
      (byte red, byte green, byte blue) = PageColors[i % PageColors.Length];
      byte[] page = SyntheticPdf.CreatePage(PageLines(i, fileName));
      byte[] preview = SyntheticPng.Create(PreviewWidth, PreviewHeight, red, green, blue);
      byte[] thumbnail = SyntheticPng.Create(ThumbnailWidth, ThumbnailHeight, red, green, blue);
      pages.Add(new PageRenditions(
        ImageExtension: ".png",
        OpenPreviewAsync: _ => Open(preview),
        OpenThumbnailAsync: _ => Open(thumbnail),
        OpenPageAsync: _ => Open(page),
        Text: SyntheticText(i, fileName)));
    }

    await Task.Delay(10, ct); // Simulate some work
    return pages;
  }

  /// <summary>The lines drawn on a page's PDF: the file name, "Page n of 2" and <see cref="SyntheticNote"/>.</summary>
  /// <param name="sourceIndex">The 0-based page index.</param>
  /// <param name="fileName">The uploaded file name.</param>
  public static IReadOnlyList<string> PageLines(int sourceIndex, string fileName) =>
  [
    fileName,
    string.Format(CultureInfo.InvariantCulture, "Page {0} of {1}", sourceIndex + 1, PageCount),
    SyntheticNote,
  ];

  /// <summary>
  /// The placeholder text of a page until OCR exists (ING-3). It holds the file name, so a search for
  /// a word of the name also finds the upload's child pages.
  /// </summary>
  /// <param name="sourceIndex">The 0-based page index.</param>
  /// <param name="fileName">The uploaded file name.</param>
  public static string SyntheticText(int sourceIndex, string fileName) =>
    $"Synthetic page text: page {sourceIndex + 1} of {PageCount} of {fileName}.";

  private static Task<Stream> Open(byte[] bytes) => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
}