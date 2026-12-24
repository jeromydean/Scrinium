using System.Globalization;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Builds the blob keys of OCR word boxes (VIEW-2): one blob per page of a source file, keyed like page texts. Unlike
/// renditions they are not a cache (they come from OCR, which can't be redone cheaply), and the name is no
/// <see cref="RenditionKind"/>, so the rendition endpoint never serves them.
/// </summary>
public static class OcrWordsKeys
{
  /// <summary>The last segment of the key.</summary>
  public const string Suffix = "ocrwords";

  /// <summary>Returns the blob key of one page's word boxes, e.g. <c>files/7c/0193…7c/0/ocrwords</c>.</summary>
  /// <param name="sourceFileId">The source file.</param>
  /// <param name="sourceIndex">The 0-based page or frame index.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative.</exception>
  public static string For(Identity sourceFileId, int sourceIndex)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);

    return BlobKeyPrefix.For(sourceFileId) + sourceIndex.ToString(CultureInfo.InvariantCulture) + "/" + Suffix;
  }
}