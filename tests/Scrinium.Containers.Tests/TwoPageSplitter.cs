using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Containers.Tests;

/// <summary>
/// A splitter for the PostgreSQL pipeline tests, which are about claims, locks and positions, not
/// rendering: every file has <see cref="PageCount"/> pages rendered as tiny stand-in bytes.
/// <c>RealSplitterStorageTests</c> runs the real splitter.
/// </summary>
internal sealed class TwoPageSplitter : IDocumentSplitter
{
  /// <summary>The pages of every file.</summary>
  public const int PageCount = 2;

  public Task<RenderedPages> RenderAsync(Stream fileStream, string fileName, RenderRequest request, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(request);
    List<PageRenditions> pages = request.PagesOf(PageCount)
      .Select(index => new PageRenditions(
        index,
        ".jpg",
        request.Includes(RenditionKind.Thumbnail) ? _ => Task.FromResult<Stream>(new MemoryStream([1])) : null,
        request.Includes(RenditionKind.Page) ? _ => Task.FromResult<Stream>(new MemoryStream([2])) : null))
      .ToList();
    return Task.FromResult(new RenderedPages(PageCount, pages));
  }
}