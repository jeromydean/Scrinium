using System.Globalization;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Builds the blob keys of pre-rendered page images. Renditions belong to a page of a source file,
/// not to a sheet, so moving, promoting or reordering sheets never touches them. They are a cache:
/// a missing one can be rendered again from the source file.
/// </summary>
public static class RenditionKeys
{
  /// <summary>Returns the blob key of one rendition, e.g. <c>3f2a...-0-thumbnail</c>.</summary>
  /// <param name="sourceFileId">The source file.</param>
  /// <param name="sourceIndex">The 0-based page or frame index.</param>
  /// <param name="kind">The rendition size.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative or <paramref name="kind"/> is unknown.</exception>
  public static string For(Identity sourceFileId, int sourceIndex, RenditionKind kind)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);

    string suffix = kind switch
    {
      RenditionKind.Thumbnail => "thumbnail",
      RenditionKind.Preview => "preview",
      RenditionKind.Page => "page",
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown rendition kind."),
    };

    return string.Join('-', sourceFileId.Value.ToString("N"), sourceIndex.ToString(CultureInfo.InvariantCulture), suffix);
  }
}