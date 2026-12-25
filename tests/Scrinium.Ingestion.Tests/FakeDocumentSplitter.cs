using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A splitter for pipeline tests: every file has <see cref="PageCount"/> pages unless a test sets <see cref="Pages"/>, each rendered as the
/// request asks with tiny stand-in bytes. It records the requests it was given.
/// </summary>
public sealed class FakeDocumentSplitter : IDocumentSplitter
{
  /// <summary>The pages of every file.</summary>
  public const int PageCount = 2;

  /// <summary>How many pages the next files have.</summary>
  public int Pages { get; set; } = PageCount;

  /// <summary>The requests in the order they arrived.</summary>
  public List<RenderRequest> Requests { get; } = new();

  /// <inheritdoc />
  public Task<RenderedPages> RenderAsync(Stream fileStream, string fileName, RenderRequest request, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentNullException.ThrowIfNull(request);
    Requests.Add(request);

    List<PageRenditions> pages = request.PagesOf(Pages)
      .Select(index => new PageRenditions(
        index,
        ".jpg",
        request.Includes(RenditionKind.Thumbnail) ? Opener(1, index) : null,
        request.Includes(RenditionKind.Page) ? Opener(2, index) : null,
        request.Includes(RenditionKind.Preview) ? Opener(3, index) : null))
      .ToList();
    return Task.FromResult(new RenderedPages(Pages, pages));
  }

  private static Func<CancellationToken, Task<Stream>> Opener(byte kind, int index) =>
    _ => Task.FromResult<Stream>(new MemoryStream([kind, (byte)index]));
}