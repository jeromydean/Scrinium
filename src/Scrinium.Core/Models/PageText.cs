using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// The extracted text of one page of a source file (OCR or a PDF text layer). Keyed by the page
/// (<see cref="SourceFileId"/>, <see cref="SourceIndex"/>), not by a sheet, so moving, promoting or
/// reordering a sheet never touches it. An empty <see cref="Text"/> means the page has no text; a
/// missing row means the text was not extracted yet.
/// </summary>
public sealed class PageText
{
  private PageText() { }

  /// <summary>The source file the page belongs to.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based page or frame index within the source file.</summary>
  public int SourceIndex { get; private set; }

  /// <summary>The page's text; empty when the page has none.</summary>
  public string Text { get; private set; } = default!;

  /// <summary>Creates the text of one page.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> or <paramref name="text"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative.</exception>
  public static PageText Create(Identity sourceFileId, int sourceIndex, string text)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentNullException.ThrowIfNull(text);

    return new PageText
    {
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      Text = text,
    };
  }
}