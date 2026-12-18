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
  // The one mapping between kinds and their key suffixes, used both to build keys and to parse
  // kind names from requests, so the two can't drift apart.
  private static readonly (RenditionKind Kind, string Name)[] Names =
  [
    (RenditionKind.Page, "page"),
    (RenditionKind.Preview, "preview"),
    (RenditionKind.Thumbnail, "thumbnail"),
  ];

  /// <summary>The kind names that <see cref="TryParseKind"/> accepts, which are also the key suffixes.</summary>
  public static IReadOnlyList<string> KindNames { get; } = Names.Select(n => n.Name).ToList().AsReadOnly();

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

    string suffix = Array.Find(Names, n => n.Kind == kind).Name
      ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown rendition kind.");

    return string.Join('-', sourceFileId.Value.ToString("N"), sourceIndex.ToString(CultureInfo.InvariantCulture), suffix);
  }

  /// <summary>
  /// Parses a kind name (<c>page</c>, <c>preview</c> or <c>thumbnail</c>, the suffixes <see cref="For"/>
  /// writes), ignoring case. Surrounding spaces and any other text are rejected.
  /// </summary>
  /// <param name="text">The name to parse.</param>
  /// <param name="kind">The parsed kind, or the default when parsing fails.</param>
  /// <returns><c>true</c> when <paramref name="text"/> names a kind.</returns>
  public static bool TryParseKind(string? text, out RenditionKind kind)
  {
    foreach ((RenditionKind candidate, string name) in Names)
    {
      if (string.Equals(text, name, StringComparison.OrdinalIgnoreCase))
      {
        kind = candidate;
        return true;
      }
    }

    kind = default;
    return false;
  }
}