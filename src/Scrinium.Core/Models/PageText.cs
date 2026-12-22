using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// The extracted text of one page of a source file (OCR or a PDF text layer, see <see cref="Source"/>). Keyed by the page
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

  /// <summary>Where the text came from: the PDF's text layer or OCR.</summary>
  public PageTextSource Source { get; private set; }

  /// <summary>Creates the text of one page.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> or <paramref name="text"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative or <paramref name="source"/> is unknown.</exception>
  public static PageText Create(Identity sourceFileId, int sourceIndex, string text, PageTextSource source)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentNullException.ThrowIfNull(text);
    if (!Enum.IsDefined(source))
    {
      throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown page text source.");
    }

    return new PageText
    {
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      Text = text,
      Source = source,
    };
  }
}