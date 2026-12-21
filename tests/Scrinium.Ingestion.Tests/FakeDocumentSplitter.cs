using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A splitter for pipeline tests: every file has <see cref="PageCount"/> pages, each rendered as the
/// request asks with tiny stand-in bytes, and each page carries <see cref="SyntheticText"/>. It records
/// the requests it was given.
/// </summary>
public sealed class FakeDocumentSplitter : IDocumentSplitter
{
  /// <summary>The pages of every file.</summary>
  public const int PageCount = 2;

  /// <summary>The requests in the order they arrived.</summary>
  public List<RenderRequest> Requests { get; } = new();

  /// <summary>The text of a page of a file.</summary>
  public static string SyntheticText(int sourceIndex, string fileName) =>
    "Synthetic text of page " + (sourceIndex + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " of " + fileName + ".";

  /// <inheritdoc />
  public Task<RenderedPages> RenderAsync(Stream fileStream, string fileName, RenderRequest request, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentNullException.ThrowIfNull(request);
    Requests.Add(request);

    List<PageRenditions> pages = request.PagesOf(PageCount)
      .Select(index => new PageRenditions(
        index,
        ".jpg",
        request.Includes(RenditionKind.Thumbnail) ? Opener(1, index) : null,
        request.Includes(RenditionKind.Page) ? Opener(2, index) : null,
        request.Includes(RenditionKind.Preview) ? Opener(3, index) : null,
        SyntheticText(index, fileName)))
      .ToList();
    return Task.FromResult(new RenderedPages(PageCount, pages));
  }

  private static Func<CancellationToken, Task<Stream>> Opener(byte kind, int index) =>
    _ => Task.FromResult<Stream>(new MemoryStream([kind, (byte)index]));
}