namespace Scrinium.Core.Ingestion;

/// <summary>
/// What a splitter renders: which pages (all, or some) and which kinds of rendition. At upload it is
/// <see cref="AtUpload"/>; a missing rendition asks for one page and one kind (RENDER-1).
/// </summary>
public sealed record RenderRequest
{
  /// <summary>Creates a request.</summary>
  /// <param name="sourceIndexes">The 0-based pages to render, or <c>null</c> for every page.</param>
  /// <param name="kinds">The renditions to render for each of those pages.</param>
  /// <exception cref="ArgumentNullException"><paramref name="kinds"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="kinds"/> or <paramref name="sourceIndexes"/> is empty, or an index is negative.</exception>
  public RenderRequest(IReadOnlyList<int>? sourceIndexes, IReadOnlyList<RenditionKind> kinds)
  {
    ArgumentNullException.ThrowIfNull(kinds);
    if (kinds.Count == 0)
    {
      throw new ArgumentException("Ask for at least one kind of rendition.", nameof(kinds));
    }

    if (sourceIndexes is not null && (sourceIndexes.Count == 0 || sourceIndexes.Any(i => i < 0)))
    {
      throw new ArgumentException("Page indexes must be 0 or more, and at least one must be given (null means every page).", nameof(sourceIndexes));
    }

    SourceIndexes = sourceIndexes?.Distinct().Order().ToList().AsReadOnly();
    Kinds = kinds.Distinct().Order().ToList().AsReadOnly();
  }

  /// <summary>What the Split stage renders: a thumbnail and the page PDF of every page. Previews are rendered on request (D18).</summary>
  public static RenderRequest AtUpload { get; } = new(null, [RenditionKind.Thumbnail, RenditionKind.Page]);

  /// <summary>The 0-based pages to render, ascending and without duplicates, or <c>null</c> for every page.</summary>
  public IReadOnlyList<int>? SourceIndexes { get; }

  /// <summary>The kinds to render, without duplicates.</summary>
  public IReadOnlyList<RenditionKind> Kinds { get; }

  /// <summary><c>true</c> when <paramref name="kind"/> is asked for.</summary>
  public bool Includes(RenditionKind kind) => Kinds.Contains(kind);

  /// <summary>
  /// The pages to render in a file of <paramref name="pageCount"/> pages: every page, or the asked-for
  /// pages that exist (an index past the end is skipped).
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageCount"/> is negative.</exception>
  public IReadOnlyList<int> PagesOf(int pageCount)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
    return SourceIndexes is null
      ? Enumerable.Range(0, pageCount).ToList()
      : SourceIndexes.Where(i => i < pageCount).ToList();
  }

  /// <inheritdoc />
  public bool Equals(RenderRequest? other) =>
    other is not null
    && Kinds.SequenceEqual(other.Kinds)
    && (SourceIndexes is null ? other.SourceIndexes is null : other.SourceIndexes is not null && SourceIndexes.SequenceEqual(other.SourceIndexes));

  /// <inheritdoc />
  public override int GetHashCode()
  {
    HashCode hash = new();
    foreach (RenditionKind kind in Kinds)
    {
      hash.Add(kind);
    }

    hash.Add(SourceIndexes is null ? -1 : SourceIndexes.Count);
    foreach (int index in SourceIndexes ?? [])
    {
      hash.Add(index);
    }

    return hash.ToHashCode();
  }
}