namespace Scrinium.Core.Interfaces;

/// <summary>
/// What a splitter rendered from one file: how many pages the file has, and the renditions of the pages
/// it was asked for. Dispose it when the renditions are stored: an out-of-process splitter deletes its
/// temporary files then.
/// </summary>
public sealed class RenderedPages : IDisposable
{
  private readonly IDisposable? _owner;

  /// <summary>Creates the result.</summary>
  /// <param name="pageCount">The number of pages or frames in the file.</param>
  /// <param name="pages">The rendered pages, in ascending <see cref="PageRenditions.SourceIndex"/> order.</param>
  /// <param name="owner">Disposed with this result (e.g. the temporary files the renditions are read from), or <c>null</c>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageCount"/> is negative.</exception>
  /// <exception cref="ArgumentException">A page's index is outside the file, repeated or out of order.</exception>
  public RenderedPages(int pageCount, IReadOnlyList<PageRenditions> pages, IDisposable? owner = null)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
    ArgumentNullException.ThrowIfNull(pages);
    for (int i = 0; i < pages.Count; i++)
    {
      int index = pages[i].SourceIndex;
      if (index < 0 || index >= pageCount || (i > 0 && index <= pages[i - 1].SourceIndex))
      {
        throw new ArgumentException($"Page {index} is outside the file's {pageCount} pages, repeated or out of order.", nameof(pages));
      }
    }

    PageCount = pageCount;
    Pages = pages;
    _owner = owner;
  }

  /// <summary>The number of pages or frames in the file.</summary>
  public int PageCount { get; }

  /// <summary>The rendered pages, in ascending page order.</summary>
  public IReadOnlyList<PageRenditions> Pages { get; }

  /// <inheritdoc />
  public void Dispose() => _owner?.Dispose();
}